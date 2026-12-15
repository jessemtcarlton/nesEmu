// C# port of rcheevos src/runtime/rc_memref.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    public static rc_memref_t rc_alloc_memref(rc_parse_state_t parse, uint address, byte size)
    {
        var memrefs = parse.memrefs;
        if (memrefs.index.TryGetValue((address, size), out var existing))
            return existing;

        /* no match found, create a new entry */
        var memref = new rc_memref_t();
        memref.value.memref_type = RC_MEMREF_TYPE_MEMREF;
        memref.value.type = RC_VALUE_TYPE_UNSIGNED;
        memref.value.size = size;
        memref.address = address;
        memrefs.memrefs.Add(memref);
        memrefs.index[(address, size)] = memref;
        return memref;
    }

    public static rc_modified_memref_t rc_alloc_modified_memref(rc_parse_state_t parse, byte size, in rc_operand_t parent,
                                                                byte modifier_type, in rc_operand_t modifier)
    {
        foreach (var existing in parse.memrefs.modified_memrefs)
        {
            if (existing.value.size == size &&
                existing.modifier_type == modifier_type &&
                rc_operands_are_equal(existing.parent, parent) &&
                rc_operands_are_equal(existing.modifier, modifier))
            {
                return existing;
            }
        }

        /* no match found, create a new entry */
        var modified_memref = new rc_modified_memref_t();
        modified_memref.value.memref_type = RC_MEMREF_TYPE_MODIFIED_MEMREF;
        modified_memref.value.size = size;
        modified_memref.value.type = rc_memsize_is_float(size) ? RC_VALUE_TYPE_FLOAT : RC_VALUE_TYPE_UNSIGNED;
        modified_memref.parent = parent;
        modified_memref.modifier = modifier;
        modified_memref.modifier_type = modifier_type;
        modified_memref.depth = 0;
        modified_memref.address = rc_operand_is_memref(modifier) ? modifier.value.memref.address : modifier.value.num;

        if (rc_operand_is_memref(parent) && parent.value.memref.value.memref_type == RC_MEMREF_TYPE_MODIFIED_MEMREF)
        {
            var parent_modified_memref = (rc_modified_memref_t)parent.value.memref;
            modified_memref.depth = (ushort)(parent_modified_memref.depth + 1);
        }

        parse.memrefs.modified_memrefs.Add(modified_memref);
        return modified_memref;
    }

    public static int rc_memrefs_count_memrefs(rc_memrefs_t memrefs) => memrefs.memrefs.Count;
    public static int rc_memrefs_count_modified_memrefs(rc_memrefs_t memrefs) => memrefs.modified_memrefs.Count;

    public static int rc_parse_memref(string memaddr, ref int pos, out byte size, out uint address)
    {
        int aux = pos;
        size = 0;
        address = 0;

        if (ch(memaddr, aux) == '0')
        {
            if (ch(memaddr, aux + 1) != 'x' && ch(memaddr, aux + 1) != 'X')
                return RC_INVALID_MEMORY_OPERAND;

            aux += 2;
            switch (ch(memaddr, aux++))
            {
                /* ordered by estimated frequency in case compiler doesn't build a jump table */
                case 'h': case 'H': size = RC_MEMSIZE_8_BITS; break;
                case ' ': size = RC_MEMSIZE_16_BITS; break;
                case 'x': case 'X': size = RC_MEMSIZE_32_BITS; break;

                case 'm': case 'M': size = RC_MEMSIZE_BIT_0; break;
                case 'n': case 'N': size = RC_MEMSIZE_BIT_1; break;
                case 'o': case 'O': size = RC_MEMSIZE_BIT_2; break;
                case 'p': case 'P': size = RC_MEMSIZE_BIT_3; break;
                case 'q': case 'Q': size = RC_MEMSIZE_BIT_4; break;
                case 'r': case 'R': size = RC_MEMSIZE_BIT_5; break;
                case 's': case 'S': size = RC_MEMSIZE_BIT_6; break;
                case 't': case 'T': size = RC_MEMSIZE_BIT_7; break;
                case 'l': case 'L': size = RC_MEMSIZE_LOW; break;
                case 'u': case 'U': size = RC_MEMSIZE_HIGH; break;
                case 'k': case 'K': size = RC_MEMSIZE_BITCOUNT; break;
                case 'w': case 'W': size = RC_MEMSIZE_24_BITS; break;
                case 'g': case 'G': size = RC_MEMSIZE_32_BITS_BE; break;
                case 'i': case 'I': size = RC_MEMSIZE_16_BITS_BE; break;
                case 'j': case 'J': size = RC_MEMSIZE_24_BITS_BE; break;

                case '0':
                    if (ch(memaddr, aux) == 'x') /* user mistyped an extra 0x: 0x0xabcd */
                        return RC_INVALID_MEMORY_OPERAND;
                    goto case '1';

                case '1': case '2': case '3': case '4':
                case '5': case '6': case '7': case '8': case '9':
                case 'a': case 'b': case 'c': case 'd': case 'e': case 'f':
                case 'A': case 'B': case 'C': case 'D': case 'E': case 'F':
                    /* legacy support - addresses without a size prefix are assumed to be 16-bit */
                    aux--;
                    size = RC_MEMSIZE_16_BITS;
                    break;

                default:
                    return RC_INVALID_MEMORY_OPERAND;
            }
        }
        else if (ch(memaddr, aux) == 'f' || ch(memaddr, aux) == 'F')
        {
            ++aux;
            switch (ch(memaddr, aux++))
            {
                case 'f': case 'F': size = RC_MEMSIZE_FLOAT; break;
                case 'b': case 'B': size = RC_MEMSIZE_FLOAT_BE; break;
                case 'h': case 'H': size = RC_MEMSIZE_DOUBLE32; break;
                case 'i': case 'I': size = RC_MEMSIZE_DOUBLE32_BE; break;
                case 'm': case 'M': size = RC_MEMSIZE_MBF32; break;
                case 'l': case 'L': size = RC_MEMSIZE_MBF32_LE; break;

                default:
                    return RC_INVALID_FP_OPERAND;
            }
        }
        else
        {
            return RC_INVALID_MEMORY_OPERAND;
        }

        ulong value = strtoul(memaddr, aux, out int end, 16);

        if (end == aux)
            return RC_INVALID_MEMORY_OPERAND;

        if (value > 0xffffffffU)
            value = 0xffffffffU;

        address = (uint)value;
        pos = end;
        return RC_OK;
    }

    static float rc_build_float(uint mantissa_bits, int exponent, bool sign)
    {
        /* 32-bit float has a 23-bit mantissa and 8-bit exponent */
        const uint implied_bit = 1 << 23;
        uint mantissa = mantissa_bits | implied_bit;
        double dbl = ((double)mantissa) / ((double)implied_bit);

        if (exponent > 127)
        {
            /* An exponent above 127 is a special number: infinity when the mantissa is zero, NaN otherwise. */
            dbl = mantissa_bits == 0 ? (double)BitConverter.Int32BitsToSingle(0x7F800000) : (double)BitConverter.Int32BitsToSingle(0x7FC00000);
        }
        else if (exponent > 0)
        {
            /* exponent from 1 to 127 is a number greater than 1 */
            while (exponent > 30)
            {
                dbl *= (double)(1 << 30);
                exponent -= 30;
            }
            dbl *= (double)((long)1 << exponent);
        }
        else if (exponent < 0)
        {
            /* exponent from -1 to -127 is a number less than 1 */

            if (exponent == -127)
            {
                /* exponent -127 (all exponent bits were zero) is a denormalized value
                 * (no implied leading bit) with exponent -126 */
                dbl = ((double)mantissa_bits) / ((double)implied_bit);
                exponent = 126;
            }
            else
            {
                exponent = -exponent;
            }

            while (exponent > 30)
            {
                dbl /= (double)(1 << 30);
                exponent -= 30;
            }
            dbl /= (double)((long)1 << exponent);
        }
        else
        {
            /* exponent of 0 requires no adjustment */
        }

        return (sign) ? (float)-dbl : (float)dbl;
    }

    static void rc_transform_memref_float(ref rc_typed_value_t value)
    {
        /* decodes an IEEE 754 float */
        uint mantissa = (value.value.u32 & 0x7FFFFF);
        int exponent = (int)((value.value.u32 >> 23) & 0xFF) - 127;
        bool sign = (value.value.u32 & 0x80000000) != 0;
        value.value.f32 = rc_build_float(mantissa, exponent, sign);
        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static void rc_transform_memref_float_be(ref rc_typed_value_t value)
    {
        /* decodes an IEEE 754 float in big endian format */
        uint mantissa = ((value.value.u32 & 0xFF000000) >> 24) |
                        ((value.value.u32 & 0x00FF0000) >> 8) |
                        ((value.value.u32 & 0x00007F00) << 8);
        int exponent = (int)(((value.value.u32 & 0x0000007F) << 1) |
                             ((value.value.u32 & 0x00008000) >> 15)) - 127;
        bool sign = (value.value.u32 & 0x00000080) != 0;
        value.value.f32 = rc_build_float(mantissa, exponent, sign);
        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static void rc_transform_memref_double32(ref rc_typed_value_t value)
    {
        /* decodes the four most significant bytes of an IEEE 754 double into a float */
        uint mantissa = (value.value.u32 & 0x000FFFFF) << 3;
        int exponent = (int)((value.value.u32 >> 20) & 0x7FF) - 1023;
        bool sign = (value.value.u32 & 0x80000000) != 0;
        value.value.f32 = rc_build_float(mantissa, exponent, sign);
        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static void rc_transform_memref_double32_be(ref rc_typed_value_t value)
    {
        /* decodes the four most significant bytes of an IEEE 754 double in big endian format into a float */
        uint mantissa = (((value.value.u32 & 0xFF000000) >> 24) |
                         ((value.value.u32 & 0x00FF0000) >> 8) |
                         ((value.value.u32 & 0x00000F00) << 8)) << 3;
        int exponent = (int)(((value.value.u32 & 0x0000007F) << 4) |
                             ((value.value.u32 & 0x0000F000) >> 12)) - 1023;
        bool sign = (value.value.u32 & 0x00000080) != 0;
        value.value.f32 = rc_build_float(mantissa, exponent, sign);
        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static void rc_transform_memref_mbf32(ref rc_typed_value_t value)
    {
        /* decodes a Microsoft Binary Format float */
        /* NOTE: 32-bit MBF is stored in memory as big endian (at least for Apple II) */
        uint mantissa = ((value.value.u32 & 0xFF000000) >> 24) |
                        ((value.value.u32 & 0x00FF0000) >> 8) |
                        ((value.value.u32 & 0x00007F00) << 8);
        int exponent = (int)(value.value.u32 & 0xFF) - 129;
        bool sign = (value.value.u32 & 0x00008000) != 0;

        if (mantissa == 0 && exponent == -129)
            value.value.f32 = (sign) ? -0.0f : 0.0f;
        else
            value.value.f32 = rc_build_float(mantissa, exponent, sign);

        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static void rc_transform_memref_mbf32_le(ref rc_typed_value_t value)
    {
        /* decodes a Microsoft Binary Format float */
        /* Locomotive BASIC (CPC) uses MBF40, but in little endian format */
        uint mantissa = value.value.u32 & 0x007FFFFF;
        int exponent = (int)(value.value.u32 >> 24) - 129;
        bool sign = (value.value.u32 & 0x00800000) != 0;

        if (mantissa == 0 && exponent == -129)
            value.value.f32 = (sign) ? -0.0f : 0.0f;
        else
            value.value.f32 = rc_build_float(mantissa, exponent, sign);

        value.type = RC_VALUE_TYPE_FLOAT;
    }

    static readonly byte[] rc_bits_set = { 0, 1, 1, 2, 1, 2, 2, 3, 1, 2, 2, 3, 2, 3, 3, 4 };

    public static void rc_transform_memref_value(ref rc_typed_value_t value, byte size)
    {
        /* ASSERT: value->type == RC_VALUE_TYPE_UNSIGNED */
        switch (size)
        {
            case RC_MEMSIZE_8_BITS:
                value.value.u32 = (value.value.u32 & 0x000000ff);
                break;

            case RC_MEMSIZE_16_BITS:
                value.value.u32 = (value.value.u32 & 0x0000ffff);
                break;

            case RC_MEMSIZE_24_BITS:
                value.value.u32 = (value.value.u32 & 0x00ffffff);
                break;

            case RC_MEMSIZE_32_BITS:
                break;

            case RC_MEMSIZE_BIT_0: value.value.u32 = (value.value.u32 >> 0) & 1; break;
            case RC_MEMSIZE_BIT_1: value.value.u32 = (value.value.u32 >> 1) & 1; break;
            case RC_MEMSIZE_BIT_2: value.value.u32 = (value.value.u32 >> 2) & 1; break;
            case RC_MEMSIZE_BIT_3: value.value.u32 = (value.value.u32 >> 3) & 1; break;
            case RC_MEMSIZE_BIT_4: value.value.u32 = (value.value.u32 >> 4) & 1; break;
            case RC_MEMSIZE_BIT_5: value.value.u32 = (value.value.u32 >> 5) & 1; break;
            case RC_MEMSIZE_BIT_6: value.value.u32 = (value.value.u32 >> 6) & 1; break;
            case RC_MEMSIZE_BIT_7: value.value.u32 = (value.value.u32 >> 7) & 1; break;

            case RC_MEMSIZE_LOW:
                value.value.u32 = value.value.u32 & 0x0f;
                break;

            case RC_MEMSIZE_HIGH:
                value.value.u32 = (value.value.u32 >> 4) & 0x0f;
                break;

            case RC_MEMSIZE_BITCOUNT:
                value.value.u32 = (uint)(rc_bits_set[(value.value.u32 & 0x0F)]
                                       + rc_bits_set[((value.value.u32 >> 4) & 0x0F)]);
                break;

            case RC_MEMSIZE_16_BITS_BE:
                value.value.u32 = ((value.value.u32 & 0xFF00) >> 8) |
                                  ((value.value.u32 & 0x00FF) << 8);
                break;

            case RC_MEMSIZE_24_BITS_BE:
                value.value.u32 = ((value.value.u32 & 0xFF0000) >> 16) |
                                   (value.value.u32 & 0x00FF00) |
                                  ((value.value.u32 & 0x0000FF) << 16);
                break;

            case RC_MEMSIZE_32_BITS_BE:
                value.value.u32 = ((value.value.u32 & 0xFF000000) >> 24) |
                                  ((value.value.u32 & 0x00FF0000) >> 8) |
                                  ((value.value.u32 & 0x0000FF00) << 8) |
                                  ((value.value.u32 & 0x000000FF) << 24);
                break;

            case RC_MEMSIZE_FLOAT:
                rc_transform_memref_float(ref value);
                break;

            case RC_MEMSIZE_FLOAT_BE:
                rc_transform_memref_float_be(ref value);
                break;

            case RC_MEMSIZE_DOUBLE32:
                rc_transform_memref_double32(ref value);
                break;

            case RC_MEMSIZE_DOUBLE32_BE:
                rc_transform_memref_double32_be(ref value);
                break;

            case RC_MEMSIZE_MBF32:
                rc_transform_memref_mbf32(ref value);
                break;

            case RC_MEMSIZE_MBF32_LE:
                rc_transform_memref_mbf32_le(ref value);
                break;

            default:
                break;
        }
    }

    static readonly uint[] rc_memref_size_bytes = {
        1, /* RC_MEMSIZE_8_BITS     */
        2, /* RC_MEMSIZE_16_BITS    */
        3, /* RC_MEMSIZE_24_BITS    */
        4, /* RC_MEMSIZE_32_BITS    */
        1, /* RC_MEMSIZE_LOW        */
        1, /* RC_MEMSIZE_HIGH       */
        1, /* RC_MEMSIZE_BIT_0      */
        1, /* RC_MEMSIZE_BIT_1      */
        1, /* RC_MEMSIZE_BIT_2      */
        1, /* RC_MEMSIZE_BIT_3      */
        1, /* RC_MEMSIZE_BIT_4      */
        1, /* RC_MEMSIZE_BIT_5      */
        1, /* RC_MEMSIZE_BIT_6      */
        1, /* RC_MEMSIZE_BIT_7      */
        1, /* RC_MEMSIZE_BITCOUNT   */
        2, /* RC_MEMSIZE_16_BITS_BE */
        3, /* RC_MEMSIZE_24_BITS_BE */
        4, /* RC_MEMSIZE_32_BITS_BE */
        4, /* RC_MEMSIZE_FLOAT      */
        4, /* RC_MEMSIZE_MBF32      */
        4, /* RC_MEMSIZE_MBF32_LE   */
        4, /* RC_MEMSIZE_FLOAT_BE   */
        4, /* RC_MEMSIZE_DOUBLE32   */
        4, /* RC_MEMSIZE_DOUBLE32_BE*/
        0, /* RC_MEMSIZE_VARIABLE   */
    };

    public static uint rc_memref_bytes(byte size)
    {
        if (size >= rc_memref_size_bytes.Length)
            return 0;

        return rc_memref_size_bytes[size];
    }

    static readonly uint[] rc_memref_masks = {
        0x000000ff, /* RC_MEMSIZE_8_BITS     */
        0x0000ffff, /* RC_MEMSIZE_16_BITS    */
        0x00ffffff, /* RC_MEMSIZE_24_BITS    */
        0xffffffff, /* RC_MEMSIZE_32_BITS    */
        0x0000000f, /* RC_MEMSIZE_LOW        */
        0x000000f0, /* RC_MEMSIZE_HIGH       */
        0x00000001, /* RC_MEMSIZE_BIT_0      */
        0x00000002, /* RC_MEMSIZE_BIT_1      */
        0x00000004, /* RC_MEMSIZE_BIT_2      */
        0x00000008, /* RC_MEMSIZE_BIT_3      */
        0x00000010, /* RC_MEMSIZE_BIT_4      */
        0x00000020, /* RC_MEMSIZE_BIT_5      */
        0x00000040, /* RC_MEMSIZE_BIT_6      */
        0x00000080, /* RC_MEMSIZE_BIT_7      */
        0x000000ff, /* RC_MEMSIZE_BITCOUNT   */
        0x0000ffff, /* RC_MEMSIZE_16_BITS_BE */
        0x00ffffff, /* RC_MEMSIZE_24_BITS_BE */
        0xffffffff, /* RC_MEMSIZE_32_BITS_BE */
        0xffffffff, /* RC_MEMSIZE_FLOAT      */
        0xffffffff, /* RC_MEMSIZE_MBF32      */
        0xffffffff, /* RC_MEMSIZE_MBF32_LE   */
        0xffffffff, /* RC_MEMSIZE_FLOAT_BE   */
        0xffffffff, /* RC_MEMSIZE_DOUBLE32   */
        0xffffffff, /* RC_MEMSIZE_DOUBLE32_BE*/
        0xffffffff  /* RC_MEMSIZE_VARIABLE   */
    };

    public static uint rc_memref_mask(byte size)
    {
        if (size >= rc_memref_masks.Length)
            return 0xffffffff;

        return rc_memref_masks[size];
    }

    /* all sizes less than 8-bits (1 byte) are mapped to 8-bits. 24-bit is mapped to 32-bit
     * as we don't expect the client to understand a request for 3 bytes. all other reads are
     * mapped to the little-endian read of the same size. */
    static readonly byte[] rc_memref_shared_sizes = {
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_8_BITS     */
        RC_MEMSIZE_16_BITS, /* RC_MEMSIZE_16_BITS    */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_24_BITS    */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_32_BITS    */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_LOW        */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_HIGH       */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_0      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_1      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_2      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_3      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_4      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_5      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_6      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BIT_7      */
        RC_MEMSIZE_8_BITS,  /* RC_MEMSIZE_BITCOUNT   */
        RC_MEMSIZE_16_BITS, /* RC_MEMSIZE_16_BITS_BE */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_24_BITS_BE */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_32_BITS_BE */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_FLOAT      */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_MBF32      */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_MBF32_LE   */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_FLOAT_BE   */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_DOUBLE32   */
        RC_MEMSIZE_32_BITS, /* RC_MEMSIZE_DOUBLE32_BE*/
        RC_MEMSIZE_32_BITS  /* RC_MEMSIZE_VARIABLE   */
    };

    public static byte rc_memref_shared_size(byte size)
    {
        if (size >= rc_memref_shared_sizes.Length)
            return size;

        return rc_memref_shared_sizes[size];
    }

    public static bool rc_memsize_is_float(byte size)
    {
        switch (size)
        {
            case RC_MEMSIZE_FLOAT:
            case RC_MEMSIZE_FLOAT_BE:
            case RC_MEMSIZE_DOUBLE32:
            case RC_MEMSIZE_DOUBLE32_BE:
            case RC_MEMSIZE_MBF32:
            case RC_MEMSIZE_MBF32_LE:
                return true;

            default:
                return false;
        }
    }

    public static int rc_get_memref_type(rc_memref_t memref) => memref.value.memref_type;

    public static uint rc_read_memory(uint address, byte size, rc_read_memory_func_t read_memory, object ud)
    {
        uint num_bytes = rc_memref_bytes(size);
        if (num_bytes == 0) /* abort if size is unknown */
            return 0;

        if (read_memory == null)
            return 0;

        Span<byte> buffer = stackalloc byte[4];
        buffer.Clear();
        read_memory(address, buffer, num_bytes, ud);

        uint value = (uint)buffer[0] | ((uint)buffer[1] << 8) | ((uint)buffer[2] << 16) | ((uint)buffer[3] << 24);
        value &= rc_memref_masks[size]; /* rc_memref_bytes ensures this index exists */
        return value;
    }

    public static void rc_update_memref_value(ref rc_memref_value_t memref, uint new_value)
    {
        if (memref.value == new_value)
        {
            memref.changed = 0;
        }
        else
        {
            memref.prior = memref.value;
            memref.value = new_value;
            memref.changed = 1;
        }
    }

    static uint rc_get_memref_value_value(in rc_memref_value_t memref, int operand_type)
    {
        switch (operand_type)
        {
            case RC_OPERAND_ADDRESS:
                return memref.value;

            case RC_OPERAND_DELTA:
                if (memref.changed == 0)
                    return memref.value;
                return memref.prior;

            case RC_OPERAND_PRIOR:
                return memref.prior;

            default:
                return memref.value;
        }
    }

    public static void rc_get_memref_value(ref rc_typed_value_t value, rc_memref_t memref, int operand_type)
    {
        value.type = memref.value.type;
        value.value.u32 = rc_get_memref_value_value(memref.value, operand_type);
    }

    public static uint rc_get_modified_memref_value(rc_modified_memref_t memref, rc_eval_state_t eval_state)
    {
        rc_typed_value_t value = default, modifier = default;

        rc_evaluate_operand(ref value, memref.parent, null);
        rc_evaluate_operand(ref modifier, memref.modifier, null);

        switch (memref.modifier_type)
        {
            case RC_OPERATOR_INDIRECT_READ:
                rc_typed_value_add(ref value, modifier);
                rc_typed_value_convert(ref value, RC_VALUE_TYPE_UNSIGNED);
                value.value.u32 = rc_read_memory(value.value.u32, memref.value.size, eval_state.read_memory, eval_state.read_memory_userdata);
                value.type = memref.value.type;
                break;

            case RC_OPERATOR_SUB_PARENT:
                /* sub parent is "-parent + modifier" */
                rc_typed_value_negate(ref value);
                rc_typed_value_add(ref value, modifier);
                rc_typed_value_convert(ref value, memref.value.type);
                break;

            case RC_OPERATOR_SUB_ACCUMULATOR:
            case RC_OPERATOR_ADD_ACCUMULATOR:
                /* sub accumulator is "parent - modifier" */
                if (memref.modifier_type == RC_OPERATOR_SUB_ACCUMULATOR)
                    rc_typed_value_negate(ref modifier);

                /* when modifying the accumulator, force the modifier to match the accumulator
                 * type instead of promoting them both to the less restrictive type.
                 *
                 *   18 - 17.5  will result in an integer. should it be 0 or 1?
                 *
                 * default: float is less restrictive, convert both to float for combine,
                 *          then convert to the memref type.
                 *   (int)((float)18 - 17.5) -> (int)(0.5) -> 0
                 *
                 * accumulator is integer: force modifier to be integer before combining
                 *   (int)(18 - (int)17.5) -> (int)(18 - 17) -> 1
                 */
                rc_typed_value_convert(ref modifier, value.type);
                rc_typed_value_add(ref value, modifier);
                rc_typed_value_convert(ref value, memref.value.type);
                break;

            default:
                rc_typed_value_combine(ref value, ref modifier, memref.modifier_type);
                rc_typed_value_convert(ref value, memref.value.type);
                break;
        }

        return value.value.u32;
    }

    public static void rc_update_memref_values(rc_memrefs_t memrefs, rc_eval_state_t eval_state)
    {
        foreach (var memref in memrefs.memrefs)
        {
            if (memref.value.type != RC_VALUE_TYPE_NONE)
                rc_update_memref_value(ref memref.value, rc_read_memory(memref.address, memref.value.size, eval_state.read_memory, eval_state.read_memory_userdata));
        }

        foreach (var modified_memref in memrefs.modified_memrefs)
            rc_update_memref_value(ref modified_memref.value, rc_get_modified_memref_value(modified_memref, eval_state));
    }
}
