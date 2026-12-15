// C# port of rcheevos src/runtime/rc_operand.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    const int RC_VALUE_MAX_NAME_LENGTH = 15;

    static int rc_parse_operand_func_call(ref rc_operand_t self, string s, ref int memaddr)
    {
        int aux = memaddr;

        if (ch(s, aux++) != '@')
            return RC_INVALID_FUNC_OPERAND;

        if (!isalpha(ch(s, aux)))
            return RC_INVALID_FUNC_OPERAND;

        while (isalnum(ch(s, aux)) || ch(s, aux) == '_')
            aux++;

        self.type = RC_OPERAND_FUNC;
        self.size = RC_MEMSIZE_32_BITS;
        self.memref_access_type = RC_OPERAND_ADDRESS;
        memaddr = aux;
        return RC_OK;
    }

    static int rc_parse_operand_variable(ref rc_operand_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        int aux = memaddr;

        /* assert: '{' has been processed */
        if (!rc_value_get_variable_name(out string var_name, RC_VALUE_MAX_NAME_LENGTH + 1, s, ref aux))
            return RC_INVALID_VARIABLE_NAME;

        if (ch(s, aux) != '}')
            return RC_INVALID_VARIABLE_NAME;
        ++aux;

        if (var_name == "recall")
        {
            if (parse.remember.type == RC_OPERAND_NONE)
            {
                self.value.memref = null;
                self.size = RC_MEMSIZE_32_BITS;
                self.memref_access_type = RC_OPERAND_ADDRESS;
            }
            else
            {
                self = parse.remember;
                self.is_combining = 0;
                self.memref_access_type = self.type;
            }
            self.type = RC_OPERAND_RECALL;
        }
        else
        { /* process named variable when feature is available.*/
            return RC_UNKNOWN_VARIABLE_NAME;
        }

        memaddr = aux;
        return RC_OK;
    }

    static int rc_parse_operand_memory(ref rc_operand_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        int aux = memaddr;
        int ret;

        switch (ch(s, aux))
        {
            case 'd': case 'D':
                self.type = RC_OPERAND_DELTA;
                ++aux;
                break;

            case 'p': case 'P':
                self.type = RC_OPERAND_PRIOR;
                ++aux;
                break;

            case 'b': case 'B':
                self.type = RC_OPERAND_BCD;
                ++aux;
                break;

            case '~':
                self.type = RC_OPERAND_INVERTED;
                ++aux;
                break;

            default:
                self.type = RC_OPERAND_ADDRESS;
                break;
        }

        self.memref_access_type = self.type;

        ret = rc_parse_memref(s, ref aux, out self.size, out uint address);
        if (ret != RC_OK)
            return ret;

        byte size = rc_memref_shared_size(self.size);
        if (size != self.size && self.type == RC_OPERAND_PRIOR)
        {
            /* if the shared size differs from the requested size and it's a prior operation, we
             * have to check to make sure both sizes use the same mask, or the prior value may be
             * updated when bits outside the mask are modified, which would make it look like the
             * current value once the mask is applied. if the mask differs, create a new
             * non-shared record for tracking the prior data. */
            if (rc_memref_mask(size) != rc_memref_mask(self.size))
                size = self.size;
        }

        if (parse.indirect_parent.type != RC_OPERAND_NONE)
        {
            rc_operand_t offset = default;
            rc_operand_set_const(ref offset, address);

            self.value.memref = rc_alloc_modified_memref(parse,
              size, parse.indirect_parent, RC_OPERATOR_INDIRECT_READ, offset);
        }
        else
        {
            self.value.memref = rc_alloc_memref(parse, address, size);
        }

        if (parse.offset < 0)
            return parse.offset;

        memaddr = aux;
        return RC_OK;
    }

    public static int rc_parse_operand(ref rc_operand_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        int aux = memaddr;
        int end;
        int ret;
        ulong value;
        bool negative;
        bool allow_decimal = false;

        self.is_combining = 0;

        switch (ch(s, aux))
        {
            case 'h': case 'H': /* hex constant */
                if (ch(s, aux + 1) != '\0' && (ch(s, aux + 2) == 'x' || ch(s, aux + 2) == 'X'))
                {
                    /* H0x1234 is a typo - either H1234 or 0xH1234 was probably meant */
                    return RC_INVALID_CONST_OPERAND;
                }

                value = strtoul(s, ++aux, out end, 16);
                if (end == aux)
                    return RC_INVALID_CONST_OPERAND;

                if (value > 0xffffffffU)
                    value = 0xffffffffU;

                rc_operand_set_const(ref self, (uint)value);

                aux = end;
                break;

            case 'f': case 'F': /* floating point constant */
                if (isalpha(ch(s, aux + 1)))
                {
                    ret = rc_parse_operand_memory(ref self, s, ref aux, parse);

                    if (ret < 0)
                        return ret;

                    break;
                }
                allow_decimal = true;
                ++aux;
                goto signed_const;

            case 'v': case 'V': /* signed integer constant */
                ++aux;
                goto signed_const;

            case '+': case '-': /* signed integer constant */
            signed_const:
                negative = false;
                if (ch(s, aux) == '-')
                {
                    negative = true;
                    ++aux;
                }
                else if (ch(s, aux) == '+')
                {
                    ++aux;
                }

                value = strtoul(s, aux, out end, 10);

                if (ch(s, end) == '.' && allow_decimal)
                {
                    /* custom parser for decimal values to ignore locale */
                    ulong shift = 1;
                    ulong fraction = 0;
                    double dbl_val;

                    aux = end + 1;
                    if (ch(s, aux) < '0' || ch(s, aux) > '9')
                        return RC_INVALID_FP_OPERAND;

                    do
                    {
                        /* only keep as many digits as will fit in a 32-bit value to prevent overflow.
                         * float only has around 7 digits of precision anyway. */
                        if (shift < 1000000000)
                        {
                            fraction *= 10;
                            fraction += (ulong)(ch(s, aux) - '0');
                            shift *= 10;
                        }
                        ++aux;
                    } while (ch(s, aux) >= '0' && ch(s, aux) <= '9');

                    if (fraction != 0)
                    {
                        /* non-zero fractional part, convert to double and merge in integer portion */
                        double dbl_fraction = ((double)fraction) / ((double)shift);
                        if (negative)
                            dbl_val = ((double)(-unchecked((long)value))) - dbl_fraction;
                        else
                            dbl_val = (double)value + dbl_fraction;
                    }
                    else
                    {
                        /* fractional part is 0, just convert the integer portion */
                        if (negative)
                            dbl_val = (double)(-unchecked((long)value));
                        else
                            dbl_val = (double)value;
                    }

                    rc_operand_set_float_const(ref self, dbl_val);
                }
                else
                {
                    /* not a floating point value, make sure something was read and advance the read pointer */
                    if (end == aux)
                        return allow_decimal ? RC_INVALID_FP_OPERAND : RC_INVALID_CONST_OPERAND;

                    aux = end;

                    if (value > 0x7fffffffU)
                        value = 0x7fffffffU;

                    if (negative)
                        rc_operand_set_const(ref self, unchecked((uint)(-(long)value)));
                    else
                        rc_operand_set_const(ref self, (uint)value);
                }
                break;

            case '{': /* variable */
                ++aux;
                ret = rc_parse_operand_variable(ref self, s, ref aux, parse);
                if (ret < 0)
                    return ret;

                break;

            case '1': case '2': case '3': case '4': case '5': /* unsigned integer constant */
            case '6': case '7': case '8': case '9':
            unsigned_const:
                value = strtoul(s, aux, out end, 10);
                if (end == aux)
                    return RC_INVALID_CONST_OPERAND;

                if (value > 0xffffffffU)
                    value = 0xffffffffU;

                rc_operand_set_const(ref self, (uint)value);

                aux = end;
                break;

            case '@':
                ret = rc_parse_operand_func_call(ref self, s, ref aux);

                if (ret < 0)
                    return ret;

                break;

            case '0':
                if (ch(s, aux + 1) != 'x' && ch(s, aux + 1) != 'X')
                    goto unsigned_const; /* to case '1' for case '0' where not '0x' */
                goto default; /* hex integer constant */

            default:
                ret = rc_parse_operand_memory(ref self, s, ref aux, parse);

                if (ret < 0)
                    return ret;

                break;
        }

        memaddr = aux;
        return RC_OK;
    }

    public static void rc_operand_set_const(ref rc_operand_t self, uint value)
    {
        self.size = RC_MEMSIZE_32_BITS;
        self.type = RC_OPERAND_CONST;
        self.memref_access_type = RC_OPERAND_NONE;
        self.value.num = value;
    }

    public static void rc_operand_set_float_const(ref rc_operand_t self, double value)
    {
        self.size = RC_MEMSIZE_FLOAT;
        self.type = RC_OPERAND_FP;
        self.memref_access_type = RC_OPERAND_NONE;
        self.value.dbl = value;
    }

    public static bool rc_operands_are_equal(in rc_operand_t left, in rc_operand_t right)
    {
        if (System.Runtime.CompilerServices.Unsafe.AreSame(
                ref System.Runtime.CompilerServices.Unsafe.AsRef(in left), ref System.Runtime.CompilerServices.Unsafe.AsRef(in right)))
            return true;

        if (left.type != right.type)
            return false;

        switch (left.type)
        {
            case RC_OPERAND_CONST:
                return (left.value.num == right.value.num);
            case RC_OPERAND_FP:
                return (left.value.dbl == right.value.dbl);
            case RC_OPERAND_RECALL:
                if (left.memref_access_type != right.memref_access_type)
                    return false;
                switch (left.memref_access_type)
                {
                    case RC_OPERAND_CONST:
                        return (left.value.num == right.value.num);
                    case RC_OPERAND_FP:
                        return (left.value.dbl == right.value.dbl);
                    default:
                        if (left.value.memref == null || right.value.memref == null) /* could not find remember */
                            return false;
                        break; /* fallthrough to memref comparison */
                }
                break;
            default:
                break;
        }

        /* comparing two memrefs - look for exact matches on type and size */
        if (left.size != right.size)
            return false;

        if (left.value.memref == right.value.memref) /* quick match if pointing to same memref */
            return true;

        if (left.value.memref == null || right.value.memref == null)
            return false;

        if (left.value.memref.value.memref_type != right.value.memref.value.memref_type)
            return false;

        switch (left.value.memref.value.memref_type)
        {
            case RC_MEMREF_TYPE_MODIFIED_MEMREF:
            {
                var left_memref = (rc_modified_memref_t)left.value.memref;
                var right_memref = (rc_modified_memref_t)right.value.memref;
                return (left_memref.modifier_type == right_memref.modifier_type &&
                        left_memref.depth == right_memref.depth &&
                        rc_operands_are_equal(left_memref.modifier, right_memref.modifier) &&
                        rc_operands_are_equal(left_memref.parent, right_memref.parent));
            }

            default:
                return (left.value.memref.address == right.value.memref.address &&
                        left.value.memref.value.size == right.value.memref.value.size);
        }
    }

    public static bool rc_operand_is_float_memref(in rc_operand_t self)
    {
        if (!rc_operand_is_memref(self))
            return false;

        if (self.value.memref.value.memref_type == RC_MEMREF_TYPE_MODIFIED_MEMREF)
        {
            var memref = (rc_modified_memref_t)self.value.memref;
            if (memref.modifier_type != RC_OPERATOR_INDIRECT_READ)
                return rc_memsize_is_float(self.value.memref.value.size);
        }

        return rc_memsize_is_float(self.size);
    }

    public static bool rc_operand_type_is_memref(byte type)
    {
        switch (type)
        {
            case RC_OPERAND_CONST:
            case RC_OPERAND_FP:
            case RC_OPERAND_FUNC:
            case RC_OPERAND_RECALL:
                return false;

            default:
                return true;
        }
    }

    public static bool rc_operand_type_is_transform(byte type) => type == RC_OPERAND_BCD || type == RC_OPERAND_INVERTED;

    public static bool rc_operand_is_memref(in rc_operand_t self) => rc_operand_type_is_memref(self.type);

    public static bool rc_operand_is_recall(in rc_operand_t self) => self.type == RC_OPERAND_RECALL;

    public static bool rc_operand_is_float(in rc_operand_t self)
    {
        if (self.type == RC_OPERAND_FP)
            return true;

        if (self.type == RC_OPERAND_RECALL)
            return rc_memsize_is_float(self.size);

        return rc_operand_is_float_memref(self);
    }

    static uint rc_transform_operand_value(uint value, in rc_operand_t self)
    {
        switch (self.type)
        {
            case RC_OPERAND_BCD:
                switch (self.size)
                {
                    case RC_MEMSIZE_8_BITS:
                        value = ((value >> 4) & 0x0f) * 10
                              + ((value) & 0x0f);
                        break;

                    case RC_MEMSIZE_16_BITS:
                    case RC_MEMSIZE_16_BITS_BE:
                        value = ((value >> 12) & 0x0f) * 1000
                              + ((value >> 8) & 0x0f) * 100
                              + ((value >> 4) & 0x0f) * 10
                              + ((value) & 0x0f);
                        break;

                    case RC_MEMSIZE_24_BITS:
                    case RC_MEMSIZE_24_BITS_BE:
                        value = ((value >> 20) & 0x0f) * 100000
                              + ((value >> 16) & 0x0f) * 10000
                              + ((value >> 12) & 0x0f) * 1000
                              + ((value >> 8) & 0x0f) * 100
                              + ((value >> 4) & 0x0f) * 10
                              + ((value) & 0x0f);
                        break;

                    case RC_MEMSIZE_32_BITS:
                    case RC_MEMSIZE_32_BITS_BE:
                    case RC_MEMSIZE_VARIABLE:
                        value = ((value >> 28) & 0x0f) * 10000000
                              + ((value >> 24) & 0x0f) * 1000000
                              + ((value >> 20) & 0x0f) * 100000
                              + ((value >> 16) & 0x0f) * 10000
                              + ((value >> 12) & 0x0f) * 1000
                              + ((value >> 8) & 0x0f) * 100
                              + ((value >> 4) & 0x0f) * 10
                              + ((value) & 0x0f);
                        break;

                    default:
                        break;
                }
                break;

            case RC_OPERAND_INVERTED:
                switch (self.size)
                {
                    case RC_MEMSIZE_LOW:
                    case RC_MEMSIZE_HIGH:
                        value ^= 0x0f;
                        break;

                    case RC_MEMSIZE_8_BITS:
                        value ^= 0xff;
                        break;

                    case RC_MEMSIZE_16_BITS:
                    case RC_MEMSIZE_16_BITS_BE:
                        value ^= 0xffff;
                        break;

                    case RC_MEMSIZE_24_BITS:
                    case RC_MEMSIZE_24_BITS_BE:
                        value ^= 0xffffff;
                        break;

                    case RC_MEMSIZE_32_BITS:
                    case RC_MEMSIZE_32_BITS_BE:
                    case RC_MEMSIZE_VARIABLE:
                        value ^= 0xffffffff;
                        break;

                    default:
                        value ^= 0x01;
                        break;
                }
                break;

            default:
                break;
        }

        return value;
    }

    public static void rc_evaluate_operand(ref rc_typed_value_t result, in rc_operand_t self, rc_eval_state_t eval_state)
    {
        /* step 1: read memory */
        switch (self.type)
        {
            case RC_OPERAND_CONST:
                result.type = RC_VALUE_TYPE_UNSIGNED;
                result.value.u32 = self.value.num;
                return;

            case RC_OPERAND_FP:
                result.type = RC_VALUE_TYPE_FLOAT;
                result.value.f32 = (float)self.value.dbl;
                return;

            case RC_OPERAND_FUNC:
                /* this feature was never actualized */
                result.type = RC_VALUE_TYPE_UNSIGNED;
                result.value.u32 = 0;
                return;

            case RC_OPERAND_RECALL:
                if (!rc_operand_type_is_memref(self.memref_access_type))
                {
                    rc_operand_t recall = self;
                    recall.type = self.memref_access_type;
                    rc_evaluate_operand(ref result, recall, eval_state);
                    return;
                }

                if (self.value.memref == null)
                {
                    result.type = RC_VALUE_TYPE_UNSIGNED;
                    result.value.u32 = 0;
                    return;
                }

                rc_get_memref_value(ref result, self.value.memref, self.memref_access_type);
                break;

            default:
                rc_get_memref_value(ref result, self.value.memref, self.type);
                break;
        }

        /* step 2: convert read memory to desired format */
        rc_transform_memref_value(ref result, self.size);

        /* step 3: apply logic (BCD/invert) */
        if (result.type == RC_VALUE_TYPE_UNSIGNED)
            result.value.u32 = rc_transform_operand_value(result.value.u32, self);
    }
}
