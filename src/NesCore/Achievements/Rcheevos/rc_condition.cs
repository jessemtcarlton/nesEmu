// C# port of rcheevos src/runtime/rc_condition.c (MIT licence - see LICENSE-rcheevos.txt).
// rc_condition_determine_comparator is ported so optimized_comparator records the same classification as upstream, but
// evaluation always takes the generic rc_evaluate_operand + rc_typed_value_compare path (the optimized comparators are
// shortcuts for it and give the same results).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    public static bool rc_operator_is_modifying(int oper)
    {
        switch (oper)
        {
            case RC_OPERATOR_AND:
            case RC_OPERATOR_XOR:
            case RC_OPERATOR_DIV:
            case RC_OPERATOR_MULT:
            case RC_OPERATOR_MOD:
            case RC_OPERATOR_ADD:
            case RC_OPERATOR_SUB:
            case RC_OPERATOR_NONE: /* NONE operator implies "* 1" */
                return true;

            default:
                return false;
        }
    }

    static int rc_parse_operator(string s, ref int memaddr)
    {
        switch (ch(s, memaddr))
        {
            case '=':
                ++memaddr;
                if (ch(s, memaddr) == '=') ++memaddr;
                return RC_OPERATOR_EQ;

            case '!':
                if (ch(s, memaddr + 1) == '=')
                {
                    memaddr += 2;
                    return RC_OPERATOR_NE;
                }
                return RC_INVALID_OPERATOR;

            case '<':
                if (ch(s, memaddr + 1) == '=')
                {
                    memaddr += 2;
                    return RC_OPERATOR_LE;
                }
                ++memaddr;
                return RC_OPERATOR_LT;

            case '>':
                if (ch(s, memaddr + 1) == '=')
                {
                    memaddr += 2;
                    return RC_OPERATOR_GE;
                }
                ++memaddr;
                return RC_OPERATOR_GT;

            case '*': ++memaddr; return RC_OPERATOR_MULT;
            case '/': ++memaddr; return RC_OPERATOR_DIV;
            case '&': ++memaddr; return RC_OPERATOR_AND;
            case '^': ++memaddr; return RC_OPERATOR_XOR;
            case '%': ++memaddr; return RC_OPERATOR_MOD;
            case '+': ++memaddr; return RC_OPERATOR_ADD;
            case '-': ++memaddr; return RC_OPERATOR_SUB;

            case '\0':/* end of string */
            case '_': /* next condition */
            case 'S': /* next condset */
            case ')': /* end of macro */
            case '$': /* maximum of values */
                /* valid condition separator, condition may not have an operator */
                return RC_OPERATOR_NONE;

            default:
                return RC_INVALID_OPERATOR;
        }
    }

    static void rc_condition_convert_to_operand(rc_condition_t condition, ref rc_operand_t operand, bool operand_is_operand1, rc_parse_state_t parse)
    {
        if (condition.oper == RC_OPERATOR_NONE)
        {
            if (!operand_is_operand1)
                operand = condition.operand1;
        }
        else
        {
            byte new_size = RC_MEMSIZE_32_BITS;
            if (rc_operand_is_float(condition.operand1) || rc_operand_is_float(condition.operand2))
                new_size = RC_MEMSIZE_FLOAT;

            /* NOTE: this makes the operand include the modification, but we have to also
             * leave the modification in the condition so the condition reflects the actual
             * definition. This doesn't affect the evaluation logic since this method is only
             * called for combining conditions and Measured, and the Measured handling function
             * ignores the operator assuming it's been handled by a modified memref chain */
            operand.value.memref = rc_alloc_modified_memref(parse,
              new_size, condition.operand1, condition.oper, condition.operand2);

            /* not actually an address, just a non-delta memref read */
            operand.type = operand.memref_access_type = RC_OPERAND_ADDRESS;

            operand.size = new_size;
        }
    }

    public static void rc_parse_condition_internal(rc_condition_t self, string s, ref int memaddr, rc_parse_state_t parse)
    {
        int aux;
        int result;
        bool can_modify = false;

        aux = memaddr;
        self.current_hits = 0;
        self.is_true = 0;
        self.optimized_comparator = 0;

        if (ch(s, aux) != '\0' && ch(s, aux + 1) == ':')
        {
            switch (ch(s, aux))
            {
                case 'p': case 'P': self.type = RC_CONDITION_PAUSE_IF; break;
                case 'r': case 'R': self.type = RC_CONDITION_RESET_IF; break;
                case 'a': case 'A': self.type = RC_CONDITION_ADD_SOURCE; can_modify = true; break;
                case 'b': case 'B': self.type = RC_CONDITION_SUB_SOURCE; can_modify = true; break;
                case 'c': case 'C': self.type = RC_CONDITION_ADD_HITS; break;
                case 'd': case 'D': self.type = RC_CONDITION_SUB_HITS; break;
                case 'n': case 'N': self.type = RC_CONDITION_AND_NEXT; break;
                case 'o': case 'O': self.type = RC_CONDITION_OR_NEXT; break;
                case 'm': case 'M': self.type = RC_CONDITION_MEASURED; break;
                case 'q': case 'Q': self.type = RC_CONDITION_MEASURED_IF; break;
                case 'i': case 'I': self.type = RC_CONDITION_ADD_ADDRESS; can_modify = true; break;
                case 't': case 'T': self.type = RC_CONDITION_TRIGGER; break;
                case 'k': case 'K': self.type = RC_CONDITION_REMEMBER; can_modify = true; break;
                case 'z': case 'Z': self.type = RC_CONDITION_RESET_NEXT_IF; break;
                case 'g': case 'G':
                    parse.measured_as_percent = 1;
                    self.type = RC_CONDITION_MEASURED;
                    break;

                /* e f h j l s u v w x y */
                default:
                    parse.offset = RC_INVALID_CONDITION_TYPE;
                    return;
            }

            aux += 2;
        }
        else
        {
            self.type = RC_CONDITION_STANDARD;
        }

        result = rc_parse_operand(ref self.operand1, s, ref aux, parse);
        if (result < 0)
        {
            parse.offset = result;
            return;
        }

        result = rc_parse_operator(s, ref aux);
        if (result < 0)
        {
            parse.offset = result;
            return;
        }

        self.oper = (byte)result;

        if (self.oper == RC_OPERATOR_NONE)
        {
            /* non-modifying statements must have a second operand */
            if (!can_modify)
            {
                /* measured does not require a second operand when used in a value */
                if (self.type != RC_CONDITION_MEASURED && parse.ignore_non_parse_errors == 0)
                {
                    parse.offset = RC_INVALID_OPERATOR;
                    return;
                }
            }

            /* provide dummy operand of '1' and no required hits */
            rc_operand_set_const(ref self.operand2, 1);
            self.required_hits = 0;
            memaddr = aux;
            return;
        }

        if (can_modify && !rc_operator_is_modifying(self.oper))
        {
            /* comparison operators are not valid on modifying statements */
            switch (self.type)
            {
                case RC_CONDITION_ADD_SOURCE:
                case RC_CONDITION_SUB_SOURCE:
                case RC_CONDITION_ADD_ADDRESS:
                    /* prevent parse errors on legacy achievements where a condition was present before changing the type */
                    self.oper = RC_OPERATOR_NONE;
                    break;

                default:
                    if (parse.ignore_non_parse_errors == 0)
                    {
                        parse.offset = RC_INVALID_OPERATOR;
                        return;
                    }
                    break;
            }
        }

        result = rc_parse_operand(ref self.operand2, s, ref aux, parse);
        if (result < 0)
        {
            parse.offset = result;
            return;
        }

        if (self.oper == RC_OPERATOR_NONE)
        {
            /* if operator is none, explicitly clear out the right side */
            rc_operand_set_const(ref self.operand2, 0);
        }

        if (ch(s, aux) == '(')
        {
            self.required_hits = (uint)strtoul(s, ++aux, out int end, 10);
            if (end == aux || ch(s, end) != ')')
            {
                parse.offset = RC_INVALID_REQUIRED_HITS;
                return;
            }

            /* if operator is none, explicitly clear out the required hits */
            if (self.oper == RC_OPERATOR_NONE)
                self.required_hits = 0;
            else
                parse.has_required_hits = 1;

            aux = end + 1;
        }
        else if (ch(s, aux) == '.')
        {
            self.required_hits = (uint)strtoul(s, ++aux, out int end, 10);
            if (end == aux || ch(s, end) != '.')
            {
                parse.offset = RC_INVALID_REQUIRED_HITS;
                return;
            }

            /* if operator is none, explicitly clear out the required hits */
            if (self.oper == RC_OPERATOR_NONE)
                self.required_hits = 0;
            else
                parse.has_required_hits = 1;

            aux = end + 1;
        }
        else
        {
            self.required_hits = 0;
        }

        self.optimized_comparator = rc_condition_determine_comparator(self);

        memaddr = aux;
    }

    public const byte RC_PROCESSING_COMPARE_DEFAULT = 0;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_CONST = 1;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_DELTA = 2;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF = 3;
    public const byte RC_PROCESSING_COMPARE_DELTA_TO_MEMREF = 4;
    public const byte RC_PROCESSING_COMPARE_DELTA_TO_CONST = 5;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED = 6;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED = 7;
    public const byte RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED = 8;
    public const byte RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED = 9;
    public const byte RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED = 10;
    public const byte RC_PROCESSING_COMPARE_ALWAYS_TRUE = 11;
    public const byte RC_PROCESSING_COMPARE_ALWAYS_FALSE = 12;

    static bool rc_test_condition_compare(uint value1, uint value2, byte oper)
    {
        switch (oper)
        {
            case RC_OPERATOR_EQ: return value1 == value2;
            case RC_OPERATOR_NE: return value1 != value2;
            case RC_OPERATOR_LT: return value1 < value2;
            case RC_OPERATOR_LE: return value1 <= value2;
            case RC_OPERATOR_GT: return value1 > value2;
            case RC_OPERATOR_GE: return value1 >= value2;
            default: return true;
        }
    }

    static byte rc_condition_determine_comparator(rc_condition_t self)
    {
        switch (self.oper)
        {
            case RC_OPERATOR_EQ:
            case RC_OPERATOR_NE:
            case RC_OPERATOR_LT:
            case RC_OPERATOR_LE:
            case RC_OPERATOR_GT:
            case RC_OPERATOR_GE:
                break;

            default:
                /* not a comparison. should not be getting compared. but if it is, legacy behavior was to return 1 */
                return RC_PROCESSING_COMPARE_ALWAYS_TRUE;
        }

        if ((self.operand1.type == RC_OPERAND_ADDRESS || self.operand1.type == RC_OPERAND_DELTA) &&
            /* TODO: allow modified memref comparisons */
            self.operand1.value.memref.value.memref_type == RC_MEMREF_TYPE_MEMREF && !rc_operand_is_float(self.operand1))
        {
            /* left side is an integer memory reference */
            bool needs_translate = (self.operand1.size != self.operand1.value.memref.value.size);

            if (self.operand2.type == RC_OPERAND_CONST)
            {
                /* right side is a constant */
                if (self.operand1.type == RC_OPERAND_ADDRESS)
                    return needs_translate ? RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED : RC_PROCESSING_COMPARE_MEMREF_TO_CONST;

                return needs_translate ? RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED : RC_PROCESSING_COMPARE_DELTA_TO_CONST;
            }
            else if ((self.operand2.type == RC_OPERAND_ADDRESS || self.operand2.type == RC_OPERAND_DELTA) &&
                     self.operand2.value.memref.value.memref_type == RC_MEMREF_TYPE_MEMREF && !rc_operand_is_float(self.operand2))
            {
                /* right side is an integer memory reference */
                bool is_same_memref = (self.operand1.value.memref == self.operand2.value.memref);
                needs_translate |= (self.operand2.size != self.operand2.value.memref.value.size);

                if (self.operand1.type == RC_OPERAND_ADDRESS)
                {
                    if (self.operand2.type == RC_OPERAND_ADDRESS)
                    {
                        if (is_same_memref && !needs_translate)
                        {
                            /* comparing a memref to itself, will evaluate to a constant */
                            return rc_test_condition_compare(0, 0, self.oper) ? RC_PROCESSING_COMPARE_ALWAYS_TRUE : RC_PROCESSING_COMPARE_ALWAYS_FALSE;
                        }

                        return needs_translate ? RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED : RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF;
                    }

                    if (is_same_memref)
                    {
                        /* delta comparison is optimized to compare with itself (for detecting change) */
                        return needs_translate ? RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED : RC_PROCESSING_COMPARE_MEMREF_TO_DELTA;
                    }
                }
                else
                {
                    if (self.operand2.type == RC_OPERAND_ADDRESS)
                    {
                        if (is_same_memref)
                        {
                            /* delta comparison is optimized to compare with itself (for detecting change) */
                            return needs_translate ? RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED : RC_PROCESSING_COMPARE_DELTA_TO_MEMREF;
                        }
                    }
                }
            }
        }

        if (self.operand1.type == RC_OPERAND_CONST && self.operand2.type == RC_OPERAND_CONST)
        {
            /* comparing constants will always generate a constant result */
            return rc_test_condition_compare(self.operand1.value.num, self.operand2.value.num, self.oper) ?
                RC_PROCESSING_COMPARE_ALWAYS_TRUE : RC_PROCESSING_COMPARE_ALWAYS_FALSE;
        }

        return RC_PROCESSING_COMPARE_DEFAULT;
    }

    static void rc_operand_addsource(ref rc_operand_t self, rc_parse_state_t parse, byte new_size)
    {
        rc_modified_memref_t modified_memref;

        if ((self.type == RC_OPERAND_DELTA || self.type == RC_OPERAND_PRIOR) &&
            self.type == parse.addsource_parent.type)
        {
            /* if adding prev(x) and prev(y), just add x and y and take the prev of that.
             * same for adding prior(x) and prior(y). */
            rc_operand_t modifier = self;
            modifier.type = parse.addsource_parent.type = RC_OPERAND_ADDRESS;

            modified_memref = rc_alloc_modified_memref(parse,
              new_size, parse.addsource_parent, parse.addsource_oper, modifier);
        }
        else
        {
            modified_memref = rc_alloc_modified_memref(parse,
              new_size, parse.addsource_parent, parse.addsource_oper, self);

            /* the modified memref will contain the combination of modified values, take the current value from that */
            self.type = self.memref_access_type = RC_OPERAND_ADDRESS;
        }

        self.value.memref = modified_memref;

        /* result of an AddSource operation is always a 32-bit integer (even if parent or modifier is a float) */
        self.size = RC_MEMSIZE_32_BITS;
    }

    public static void rc_condition_update_parse_state(rc_condition_t condition, rc_parse_state_t parse)
    {
        /* type of values in the chain are determined by the parent.
         * the last element of a chain is determined by the operand
         *
         * 1   + 1.5 + 1.75 + 1.0 =>   (int)1   +   (int)1   +   (int)1    + (float)1   = (float)4.0
         * 1.0 + 1.5 + 1.75 + 1.0 => (float)1.0 + (float)1.5 + (float)1.75 + (float)1.0 = (float)5.25
         * 1.0 + 1.5 + 1.75 + 1   => (float)1.0 + (float)1.5 + (float)1.75 +   (int)1   =   (int)5
         */

        switch (condition.type)
        {
            case RC_CONDITION_ADD_ADDRESS:
                if (condition.oper != RC_OPERAND_NONE)
                    rc_condition_convert_to_operand(condition, ref parse.indirect_parent, false, parse);
                else
                    parse.indirect_parent = condition.operand1;

                break;

            case RC_CONDITION_ADD_SOURCE:
                if (parse.addsource_parent.type == RC_OPERAND_NONE)
                {
                    rc_condition_convert_to_operand(condition, ref parse.addsource_parent, false, parse);
                }
                else
                {
                    rc_operand_t cond_operand = default;
                    /* type determined by parent */
                    byte new_size = rc_operand_is_float(parse.addsource_parent) ? RC_MEMSIZE_FLOAT : RC_MEMSIZE_32_BITS;

                    rc_condition_convert_to_operand(condition, ref cond_operand, false, parse);
                    rc_operand_addsource(ref cond_operand, parse, new_size);
                    parse.addsource_parent = cond_operand;
                }

                parse.addsource_oper = RC_OPERATOR_ADD_ACCUMULATOR;
                parse.indirect_parent.type = RC_OPERAND_NONE;
                break;

            case RC_CONDITION_SUB_SOURCE:
                if (parse.addsource_parent.type == RC_OPERAND_NONE)
                {
                    rc_condition_convert_to_operand(condition, ref parse.addsource_parent, false, parse);
                    parse.addsource_oper = RC_OPERATOR_SUB_PARENT;
                }
                else
                {
                    rc_operand_t cond_operand = default;
                    /* type determined by parent */
                    byte new_size = rc_operand_is_float(parse.addsource_parent) ? RC_MEMSIZE_FLOAT : RC_MEMSIZE_32_BITS;

                    if (parse.addsource_oper == RC_OPERATOR_ADD_ACCUMULATOR && !rc_operand_is_memref(parse.addsource_parent))
                    {
                        /* if the previous element was a constant we have to turn it into a memref by adding zero */
                        rc_operand_t zero = default;
                        rc_operand_set_const(ref zero, 0);
                        var memref = rc_alloc_modified_memref(parse,
                            parse.addsource_parent.size, parse.addsource_parent, RC_OPERATOR_ADD_ACCUMULATOR, zero);
                        parse.addsource_parent.value.memref = memref;
                        parse.addsource_parent.type = RC_OPERAND_ADDRESS;
                    }
                    else if (parse.addsource_oper == RC_OPERATOR_SUB_PARENT)
                    {
                        /* if the previous element was also a SubSource, we have to insert a 0 and start subtracting from there */
                        rc_operand_t zero = default;

                        if (rc_operand_is_float(parse.addsource_parent))
                            rc_operand_set_float_const(ref zero, 0.0);
                        else
                            rc_operand_set_const(ref zero, 0);

                        var negate = rc_alloc_modified_memref(parse, new_size, parse.addsource_parent, RC_OPERATOR_SUB_PARENT, zero);
                        parse.addsource_parent.value.memref = negate;
                        parse.addsource_parent.size = zero.size;

                        if (parse.addsource_parent.type == RC_OPERAND_CONST)
                        {
                            parse.addsource_parent.value.num = rc_get_modified_memref_value(negate, null);
                        }
                        else if (parse.addsource_parent.type == RC_OPERAND_FP)
                        {
                            rc_typed_value_t typed_value = default;
                            typed_value.value.u32 = rc_get_modified_memref_value(negate, null);
                            parse.addsource_parent.value.dbl = (double)typed_value.value.f32;
                        }
                        else
                        {
                            /* not actually an address, just a non-delta memref read */
                            parse.addsource_parent.type = parse.addsource_parent.memref_access_type = RC_OPERAND_ADDRESS;
                        }
                    }

                    /* subtract the condition from the chain */
                    parse.addsource_oper = RC_OPERATOR_SUB_ACCUMULATOR;
                    rc_condition_convert_to_operand(condition, ref cond_operand, false, parse);
                    rc_operand_addsource(ref cond_operand, parse, new_size);
                    parse.addsource_parent = cond_operand;

                    /* indicate the next value can be added to the chain */
                    parse.addsource_oper = RC_OPERATOR_ADD_ACCUMULATOR;
                }

                parse.indirect_parent.type = RC_OPERAND_NONE;
                break;

            case RC_CONDITION_REMEMBER:
                if (condition.operand1.type == RC_OPERAND_RECALL &&
                    condition.oper == RC_OPERATOR_NONE &&
                    parse.addsource_parent.type == RC_OPERAND_NONE &&
                    parse.indirect_parent.type == RC_OPERAND_NONE)
                {
                    /* Remembering {recall} without any modifications is a no-op */
                    break;
                }

                rc_condition_convert_to_operand(condition, ref condition.operand1, true, parse);

                if (parse.addsource_parent.type != RC_OPERAND_NONE)
                {
                    /* type determined by leaf */
                    rc_operand_addsource(ref condition.operand1, parse, condition.operand1.size);
                    condition.operand1.is_combining = 1;
                }

                parse.remember = condition.operand1;

                parse.addsource_parent.type = RC_OPERAND_NONE;
                parse.indirect_parent.type = RC_OPERAND_NONE;
                break;

            case RC_CONDITION_MEASURED:
                /* Measured condition can have modifiers in values */
                if (parse.is_value != 0)
                {
                    switch (condition.oper)
                    {
                        case RC_OPERATOR_AND:
                        case RC_OPERATOR_XOR:
                        case RC_OPERATOR_DIV:
                        case RC_OPERATOR_MULT:
                        case RC_OPERATOR_MOD:
                        case RC_OPERATOR_ADD:
                        case RC_OPERATOR_SUB:
                            rc_condition_convert_to_operand(condition, ref condition.operand1, true, parse);
                            break;

                        default:
                            break;
                    }
                }
                goto default;

            default:
                if (parse.addsource_parent.type != RC_OPERAND_NONE)
                {
                    /* type determined by leaf */
                    if (parse.addsource_oper == RC_OPERATOR_ADD_ACCUMULATOR)
                        parse.addsource_oper = RC_OPERATOR_ADD;

                    rc_operand_addsource(ref condition.operand1, parse, condition.operand1.size);
                    condition.operand1.is_combining = 1;

                    condition.optimized_comparator = rc_condition_determine_comparator(condition);
                }

                parse.addsource_parent.type = RC_OPERAND_NONE;
                parse.indirect_parent.type = RC_OPERAND_NONE;
                break;
        }
    }

    static rc_modified_memref_t rc_operand_get_modified_memref(in rc_operand_t operand)
    {
        if (!rc_operand_is_memref(operand))
            return null;

        if (operand.value.memref == null || operand.value.memref.value.memref_type != RC_MEMREF_TYPE_MODIFIED_MEMREF)
            return null;

        return (rc_modified_memref_t)operand.value.memref;
    }

    /* rc_condition_update_parse_state will mutate the operand1 to point at the modified memref
     * containing the accumulated result up until that point. this function returns the original
     * unmodified operand1 from parsing the definition.
     */
    public static rc_operand_t rc_condition_get_real_operand1(rc_condition_t self)
    {
        rc_operand_t operand = self.operand1;
        rc_modified_memref_t modified_memref;

        if (operand.is_combining != 0)
        {
            /* operand = "previous + current" - extract current */
            var combining_modified_memref = rc_operand_get_modified_memref(operand);
            if (combining_modified_memref != null)
                operand = combining_modified_memref.modifier;
        }

        /* modifying operators are merged into an rc_modified_memref_t
         * if operand1 is a modified memref, assume it's been merged with the right side and
         * extract the parent which is the actual operand1. */
        modified_memref = rc_operand_get_modified_memref(operand);
        if (modified_memref != null)
        {
            if (modified_memref.modifier_type == RC_OPERATOR_INDIRECT_READ)
            {
                /* if the modified memref is an indirect read, the parent is the indirect
                 * address and the modifier is the offset. the actual size and address are
                 * stored in the modified memref - use it */
            }
            else if (rc_operator_is_modifying(self.oper) && self.oper != RC_OPERATOR_NONE)
            {
                /* operand = "parent*modifier" - extract parent.modifier will already be in operand2 */
                operand = modified_memref.parent;
            }
        }

        return operand;
    }

    public static bool rc_condition_is_combining(rc_condition_t self)
    {
        switch (self.type)
        {
            case RC_CONDITION_STANDARD:
            case RC_CONDITION_PAUSE_IF:
            case RC_CONDITION_RESET_IF:
            case RC_CONDITION_MEASURED_IF:
            case RC_CONDITION_TRIGGER:
            case RC_CONDITION_MEASURED:
                return false;

            default:
                return true;
        }
    }

    public static int rc_test_condition(rc_condition_t self, rc_eval_state_t eval_state)
    {
        rc_typed_value_t value1 = default, value2 = default;

        rc_evaluate_operand(ref value1, self.operand1, eval_state);
        rc_evaluate_operand(ref value2, self.operand2, eval_state);

        return rc_typed_value_compare(value1, value2, self.oper);
    }

    public static void rc_evaluate_condition_value(ref rc_typed_value_t value, rc_condition_t self, rc_eval_state_t eval_state)
    {
        rc_typed_value_t amount = default;

        rc_evaluate_operand(ref value, self.operand1, eval_state);
        rc_evaluate_operand(ref amount, self.operand2, eval_state);

        rc_typed_value_combine(ref value, ref amount, self.oper);
    }
}
