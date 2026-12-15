// C# port of rcheevos src/runtime/rc_typed_value.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    const float FLT_EPSILON = 1.192092896e-07F;

    public static void rc_typed_value_convert(ref rc_typed_value_t value, byte new_type)
    {
        switch (new_type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                switch (value.type)
                {
                    case RC_VALUE_TYPE_UNSIGNED:
                        return;
                    case RC_VALUE_TYPE_SIGNED:
                        value.value.u32 = unchecked((uint)value.value.i32);
                        break;
                    case RC_VALUE_TYPE_FLOAT:
                        /* cast to a signed 64-bit value, then convert to unsigned (see upstream comment re ARM64). */
                        value.value.u32 = unchecked((uint)(long)value.value.f32);
                        break;
                    default:
                        value.value.u32 = 0;
                        break;
                }
                break;

            case RC_VALUE_TYPE_SIGNED:
                switch (value.type)
                {
                    case RC_VALUE_TYPE_SIGNED:
                        return;
                    case RC_VALUE_TYPE_UNSIGNED:
                        value.value.i32 = unchecked((int)value.value.u32);
                        break;
                    case RC_VALUE_TYPE_FLOAT:
                        value.value.i32 = unchecked((int)value.value.f32);
                        break;
                    default:
                        value.value.i32 = 0;
                        break;
                }
                break;

            case RC_VALUE_TYPE_FLOAT:
                switch (value.type)
                {
                    case RC_VALUE_TYPE_FLOAT:
                        return;
                    case RC_VALUE_TYPE_UNSIGNED:
                        value.value.f32 = (float)value.value.u32;
                        break;
                    case RC_VALUE_TYPE_SIGNED:
                        value.value.f32 = (float)value.value.i32;
                        break;
                    default:
                        value.value.f32 = 0.0f;
                        break;
                }
                break;

            default:
                break;
        }

        value.type = new_type;
    }

    static rc_typed_value_t rc_typed_value_convert_into(in rc_typed_value_t source, byte new_type)
    {
        var dest = source;
        rc_typed_value_convert(ref dest, new_type);
        return dest;
    }

    public static void rc_typed_value_negate(ref rc_typed_value_t value)
    {
        switch (value.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                rc_typed_value_convert(ref value, RC_VALUE_TYPE_SIGNED);
                value.value.i32 = unchecked(-(value.value.i32));
                break;
            case RC_VALUE_TYPE_SIGNED:
                value.value.i32 = unchecked(-(value.value.i32));
                break;
            case RC_VALUE_TYPE_FLOAT:
                value.value.f32 = -(value.value.f32);
                break;
            default:
                break;
        }
    }

    public static void rc_typed_value_add(ref rc_typed_value_t value, in rc_typed_value_t amount_in)
    {
        rc_typed_value_t amount = amount_in;

        if (amount.type != value.type && value.type != RC_VALUE_TYPE_NONE)
        {
            if (amount.type == RC_VALUE_TYPE_FLOAT)
                rc_typed_value_convert(ref value, RC_VALUE_TYPE_FLOAT);
            else
                amount = rc_typed_value_convert_into(amount_in, value.type);
        }

        switch (value.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                value.value.u32 = unchecked(value.value.u32 + amount.value.u32);
                break;
            case RC_VALUE_TYPE_SIGNED:
                value.value.i32 = unchecked(value.value.i32 + amount.value.i32);
                break;
            case RC_VALUE_TYPE_FLOAT:
                value.value.f32 += amount.value.f32;
                break;
            case RC_VALUE_TYPE_NONE:
                value = amount;
                break;
            default:
                break;
        }
    }

    public static void rc_typed_value_multiply(ref rc_typed_value_t value, in rc_typed_value_t amount)
    {
        switch (value.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                switch (amount.type)
                {
                    case RC_VALUE_TYPE_UNSIGNED:
                        /* unsigned multiplication truncates to 32 bits, which allows negative multiplication through twos-complements */
                        value.value.u32 = unchecked(value.value.u32 * amount.value.u32);
                        break;
                    case RC_VALUE_TYPE_SIGNED:
                        value.value.u32 = unchecked(value.value.u32 * (uint)amount.value.i32);
                        break;
                    case RC_VALUE_TYPE_FLOAT:
                        rc_typed_value_convert(ref value, RC_VALUE_TYPE_FLOAT);
                        value.value.f32 *= amount.value.f32;
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        break;
                }
                break;

            case RC_VALUE_TYPE_SIGNED:
                switch (amount.type)
                {
                    case RC_VALUE_TYPE_SIGNED:
                        value.value.i32 = unchecked(value.value.i32 * amount.value.i32);
                        break;
                    case RC_VALUE_TYPE_UNSIGNED:
                        value.value.i32 = unchecked(value.value.i32 * (int)amount.value.u32);
                        break;
                    case RC_VALUE_TYPE_FLOAT:
                        rc_typed_value_convert(ref value, RC_VALUE_TYPE_FLOAT);
                        value.value.f32 *= amount.value.f32;
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        break;
                }
                break;

            case RC_VALUE_TYPE_FLOAT:
                if (amount.type == RC_VALUE_TYPE_NONE)
                {
                    value.type = RC_VALUE_TYPE_NONE;
                }
                else
                {
                    var converted = rc_typed_value_convert_into(amount, RC_VALUE_TYPE_FLOAT);
                    value.value.f32 *= converted.value.f32;
                }
                break;

            default:
                value.type = RC_VALUE_TYPE_NONE;
                break;
        }
    }

    // C's INT_MIN / -1 and INT_MIN % -1 trap on x86; C# throws. Upstream never relies on them; give the wrapped results.
    static int sdiv(int a, int b) => b == -1 ? unchecked(-a) : a / b;
    static int smod(int a, int b) => b == -1 ? 0 : a % b;

    public static void rc_typed_value_divide(ref rc_typed_value_t value, in rc_typed_value_t amount_in)
    {
        rc_typed_value_t amount = amount_in;

        switch (amount.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                if (amount.value.u32 == 0)
                { /* divide by zero */
                    value.type = RC_VALUE_TYPE_NONE;
                    return;
                }

                switch (value.type)
                {
                    case RC_VALUE_TYPE_UNSIGNED: /* integer math */
                        value.value.u32 /= amount.value.u32;
                        return;
                    case RC_VALUE_TYPE_SIGNED: /* integer math */
                        value.value.i32 = sdiv(value.value.i32, unchecked((int)amount.value.u32));
                        return;
                    case RC_VALUE_TYPE_FLOAT:
                        amount = rc_typed_value_convert_into(amount_in, RC_VALUE_TYPE_FLOAT);
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        return;
                }
                break;

            case RC_VALUE_TYPE_SIGNED:
                if (amount.value.i32 == 0)
                { /* divide by zero */
                    value.type = RC_VALUE_TYPE_NONE;
                    return;
                }

                switch (value.type)
                {
                    case RC_VALUE_TYPE_SIGNED: /* integer math */
                        value.value.i32 = sdiv(value.value.i32, amount.value.i32);
                        return;
                    case RC_VALUE_TYPE_UNSIGNED: /* integer math */
                        value.value.u32 /= unchecked((uint)amount.value.i32);
                        return;
                    case RC_VALUE_TYPE_FLOAT:
                        amount = rc_typed_value_convert_into(amount_in, RC_VALUE_TYPE_FLOAT);
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        return;
                }
                break;

            case RC_VALUE_TYPE_FLOAT:
                break;

            default:
                value.type = RC_VALUE_TYPE_NONE;
                return;
        }

        if (amount.value.f32 == 0.0)
        { /* divide by zero */
            value.type = RC_VALUE_TYPE_NONE;
            return;
        }

        rc_typed_value_convert(ref value, RC_VALUE_TYPE_FLOAT);
        value.value.f32 /= amount.value.f32;
    }

    public static void rc_typed_value_modulus(ref rc_typed_value_t value, in rc_typed_value_t amount_in)
    {
        rc_typed_value_t amount = amount_in;

        switch (amount.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                if (amount.value.u32 == 0)
                { /* divide by zero */
                    value.type = RC_VALUE_TYPE_NONE;
                    return;
                }

                switch (value.type)
                {
                    case RC_VALUE_TYPE_UNSIGNED: /* integer math */
                        value.value.u32 %= amount.value.u32;
                        return;
                    case RC_VALUE_TYPE_SIGNED: /* integer math */
                        value.value.i32 = smod(value.value.i32, unchecked((int)amount.value.u32));
                        return;
                    case RC_VALUE_TYPE_FLOAT:
                        amount = rc_typed_value_convert_into(amount_in, RC_VALUE_TYPE_FLOAT);
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        return;
                }
                break;

            case RC_VALUE_TYPE_SIGNED:
                if (amount.value.i32 == 0)
                { /* divide by zero */
                    value.type = RC_VALUE_TYPE_NONE;
                    return;
                }

                switch (value.type)
                {
                    case RC_VALUE_TYPE_SIGNED: /* integer math */
                        value.value.i32 = smod(value.value.i32, amount.value.i32);
                        return;
                    case RC_VALUE_TYPE_UNSIGNED: /* integer math */
                        value.value.u32 %= unchecked((uint)amount.value.i32);
                        return;
                    case RC_VALUE_TYPE_FLOAT:
                        amount = rc_typed_value_convert_into(amount_in, RC_VALUE_TYPE_FLOAT);
                        break;
                    default:
                        value.type = RC_VALUE_TYPE_NONE;
                        return;
                }
                break;

            case RC_VALUE_TYPE_FLOAT:
                break;

            default:
                value.type = RC_VALUE_TYPE_NONE;
                return;
        }

        if (amount.value.f32 == 0.0)
        { /* divide by zero */
            value.type = RC_VALUE_TYPE_NONE;
            return;
        }

        rc_typed_value_convert(ref value, RC_VALUE_TYPE_FLOAT);
        value.value.f32 = (float)((double)value.value.f32 % (double)amount.value.f32) /* fmod */;
    }

    public static void rc_typed_value_combine(ref rc_typed_value_t value, ref rc_typed_value_t amount, byte oper)
    {
        switch (oper)
        {
            case RC_OPERATOR_MULT:
                rc_typed_value_multiply(ref value, amount);
                break;

            case RC_OPERATOR_DIV:
                rc_typed_value_divide(ref value, amount);
                break;

            case RC_OPERATOR_AND:
                rc_typed_value_convert(ref value, RC_VALUE_TYPE_UNSIGNED);
                rc_typed_value_convert(ref amount, RC_VALUE_TYPE_UNSIGNED);
                value.value.u32 &= amount.value.u32;
                break;

            case RC_OPERATOR_XOR:
                rc_typed_value_convert(ref value, RC_VALUE_TYPE_UNSIGNED);
                rc_typed_value_convert(ref amount, RC_VALUE_TYPE_UNSIGNED);
                value.value.u32 ^= amount.value.u32;
                break;

            case RC_OPERATOR_MOD:
                rc_typed_value_modulus(ref value, amount);
                break;

            case RC_OPERATOR_ADD:
                rc_typed_value_add(ref value, amount);
                break;

            case RC_OPERATOR_SUB:
                rc_typed_value_negate(ref amount);
                rc_typed_value_add(ref value, amount);
                break;
        }
    }

    static int rc_typed_value_compare_floats(float f1, float f2, byte oper)
    {
        if (f1 == f2)
        {
            /* exactly equal */
        }
        else
        {
            /* attempt to match 7 significant digits (24-bit mantissa supports just over 7 significant decimal digits) */
            float abs1 = (f1 < 0) ? -f1 : f1;
            float abs2 = (f2 < 0) ? -f2 : f2;
            float threshold = ((abs1 < abs2) ? abs1 : abs2) * FLT_EPSILON;
            float diff = f1 - f2;
            float abs_diff = (diff < 0) ? -diff : diff;

            if (abs_diff <= threshold)
            {
                /* approximately equal */
            }
            else if (diff > threshold)
            {
                /* greater */
                switch (oper)
                {
                    case RC_OPERATOR_NE:
                    case RC_OPERATOR_GT:
                    case RC_OPERATOR_GE:
                        return 1;

                    default:
                        return 0;
                }
            }
            else
            {
                /* lesser */
                switch (oper)
                {
                    case RC_OPERATOR_NE:
                    case RC_OPERATOR_LT:
                    case RC_OPERATOR_LE:
                        return 1;

                    default:
                        return 0;
                }
            }
        }

        /* exactly or approximately equal */
        switch (oper)
        {
            case RC_OPERATOR_EQ:
            case RC_OPERATOR_GE:
            case RC_OPERATOR_LE:
                return 1;

            default:
                return 0;
        }
    }

    public static int rc_typed_value_compare(in rc_typed_value_t value1_in, in rc_typed_value_t value2_in, byte oper)
    {
        rc_typed_value_t value1 = value1_in, value2 = value2_in;

        if (value2.type != value1.type)
        {
            /* if either side is a float, convert both sides to float. otherwise, assume the signed-ness of the left side. */
            if (value2.type == RC_VALUE_TYPE_FLOAT)
                value1 = rc_typed_value_convert_into(value1_in, value2.type);
            else
                value2 = rc_typed_value_convert_into(value2_in, value1.type);
        }

        switch (value1.type)
        {
            case RC_VALUE_TYPE_UNSIGNED:
                switch (oper)
                {
                    case RC_OPERATOR_EQ: return value1.value.u32 == value2.value.u32 ? 1 : 0;
                    case RC_OPERATOR_NE: return value1.value.u32 != value2.value.u32 ? 1 : 0;
                    case RC_OPERATOR_LT: return value1.value.u32 < value2.value.u32 ? 1 : 0;
                    case RC_OPERATOR_LE: return value1.value.u32 <= value2.value.u32 ? 1 : 0;
                    case RC_OPERATOR_GT: return value1.value.u32 > value2.value.u32 ? 1 : 0;
                    case RC_OPERATOR_GE: return value1.value.u32 >= value2.value.u32 ? 1 : 0;
                    default: return 1;
                }

            case RC_VALUE_TYPE_SIGNED:
                switch (oper)
                {
                    case RC_OPERATOR_EQ: return value1.value.i32 == value2.value.i32 ? 1 : 0;
                    case RC_OPERATOR_NE: return value1.value.i32 != value2.value.i32 ? 1 : 0;
                    case RC_OPERATOR_LT: return value1.value.i32 < value2.value.i32 ? 1 : 0;
                    case RC_OPERATOR_LE: return value1.value.i32 <= value2.value.i32 ? 1 : 0;
                    case RC_OPERATOR_GT: return value1.value.i32 > value2.value.i32 ? 1 : 0;
                    case RC_OPERATOR_GE: return value1.value.i32 >= value2.value.i32 ? 1 : 0;
                    default: return 1;
                }

            case RC_VALUE_TYPE_FLOAT:
                return rc_typed_value_compare_floats(value1.value.f32, value2.value.f32, oper);

            default:
                return 1;
        }
    }
}
