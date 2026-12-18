// Translated from rcheevos test_rc_memref.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_memref
{
    static void test_mask(byte size, uint expected)
    {
  ASSERT_NUM_EQUALS(rc_memref_mask(size), expected);
    }

    public static void test_shared_masks()
    {
  TEST("test_mask(RC_MEMSIZE_8_BITS, 0x000000ff)", () => test_mask(RC_MEMSIZE_8_BITS, 0x000000ff));
  TEST("test_mask(RC_MEMSIZE_BIT_0, 0x00000001)", () => test_mask(RC_MEMSIZE_BIT_0, 0x00000001));
  TEST("test_mask(RC_MEMSIZE_BIT_1, 0x00000002)", () => test_mask(RC_MEMSIZE_BIT_1, 0x00000002));
  TEST("test_mask(RC_MEMSIZE_BIT_2, 0x00000004)", () => test_mask(RC_MEMSIZE_BIT_2, 0x00000004));
  TEST("test_mask(RC_MEMSIZE_BIT_3, 0x00000008)", () => test_mask(RC_MEMSIZE_BIT_3, 0x00000008));
  TEST("test_mask(RC_MEMSIZE_BIT_4, 0x00000010)", () => test_mask(RC_MEMSIZE_BIT_4, 0x00000010));
  TEST("test_mask(RC_MEMSIZE_BIT_5, 0x00000020)", () => test_mask(RC_MEMSIZE_BIT_5, 0x00000020));
  TEST("test_mask(RC_MEMSIZE_BIT_6, 0x00000040)", () => test_mask(RC_MEMSIZE_BIT_6, 0x00000040));
  TEST("test_mask(RC_MEMSIZE_BIT_7, 0x00000080)", () => test_mask(RC_MEMSIZE_BIT_7, 0x00000080));
  TEST("test_mask(RC_MEMSIZE_LOW, 0x0000000f)", () => test_mask(RC_MEMSIZE_LOW, 0x0000000f));
  TEST("test_mask(RC_MEMSIZE_HIGH, 0x000000f0)", () => test_mask(RC_MEMSIZE_HIGH, 0x000000f0));
  TEST("test_mask(RC_MEMSIZE_BITCOUNT, 0x000000ff)", () => test_mask(RC_MEMSIZE_BITCOUNT, 0x000000ff));
  TEST("test_mask(RC_MEMSIZE_16_BITS, 0x0000ffff)", () => test_mask(RC_MEMSIZE_16_BITS, 0x0000ffff));
  TEST("test_mask(RC_MEMSIZE_16_BITS_BE, 0x0000ffff)", () => test_mask(RC_MEMSIZE_16_BITS_BE, 0x0000ffff));
  TEST("test_mask(RC_MEMSIZE_24_BITS, 0x00ffffff)", () => test_mask(RC_MEMSIZE_24_BITS, 0x00ffffff));
  TEST("test_mask(RC_MEMSIZE_24_BITS_BE, 0x00ffffff)", () => test_mask(RC_MEMSIZE_24_BITS_BE, 0x00ffffff));
  TEST("test_mask(RC_MEMSIZE_32_BITS, 0xffffffff)", () => test_mask(RC_MEMSIZE_32_BITS, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_32_BITS_BE, 0xffffffff)", () => test_mask(RC_MEMSIZE_32_BITS_BE, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_FLOAT, 0xffffffff)", () => test_mask(RC_MEMSIZE_FLOAT, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_FLOAT_BE, 0xffffffff)", () => test_mask(RC_MEMSIZE_FLOAT_BE, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_DOUBLE32, 0xffffffff)", () => test_mask(RC_MEMSIZE_DOUBLE32, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_DOUBLE32_BE, 0xffffffff)", () => test_mask(RC_MEMSIZE_DOUBLE32_BE, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_MBF32, 0xffffffff)", () => test_mask(RC_MEMSIZE_MBF32, 0xffffffff));
  TEST("test_mask(RC_MEMSIZE_VARIABLE, 0xffffffff)", () => test_mask(RC_MEMSIZE_VARIABLE, 0xffffffff));
    }

    static void test_shared_size(byte size, byte expected)
    {
  ASSERT_NUM_EQUALS(rc_memref_shared_size(size), expected);
    }

    public static void test_shared_sizes()
    {
  TEST("test_shared_size(RC_MEMSIZE_8_BITS, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_8_BITS, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_0, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_0, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_1, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_1, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_2, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_2, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_3, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_3, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_4, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_4, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_5, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_5, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_6, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_6, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BIT_7, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BIT_7, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_LOW, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_LOW, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_HIGH, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_HIGH, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_BITCOUNT, RC_MEMSIZE_8_BITS)", () => test_shared_size(RC_MEMSIZE_BITCOUNT, RC_MEMSIZE_8_BITS));
  TEST("test_shared_size(RC_MEMSIZE_16_BITS, RC_MEMSIZE_16_BITS)", () => test_shared_size(RC_MEMSIZE_16_BITS, RC_MEMSIZE_16_BITS));
  TEST("test_shared_size(RC_MEMSIZE_16_BITS_BE, RC_MEMSIZE_16_BITS)", () => test_shared_size(RC_MEMSIZE_16_BITS_BE, RC_MEMSIZE_16_BITS));
  TEST("test_shared_size(RC_MEMSIZE_24_BITS, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_24_BITS, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_24_BITS_BE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_24_BITS_BE, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_32_BITS, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_32_BITS, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_32_BITS_BE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_32_BITS_BE, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_FLOAT, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_FLOAT, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_FLOAT_BE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_FLOAT_BE, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_DOUBLE32, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_DOUBLE32, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_DOUBLE32_BE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_DOUBLE32_BE, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_MBF32, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_MBF32, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_MBF32_LE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_MBF32_LE, RC_MEMSIZE_32_BITS));
  TEST("test_shared_size(RC_MEMSIZE_VARIABLE, RC_MEMSIZE_32_BITS)", () => test_shared_size(RC_MEMSIZE_VARIABLE, RC_MEMSIZE_32_BITS));
    }

    static void test_transform(uint value, byte size, uint expected)
    {
  rc_typed_value_t typed_value = default;
  typed_value.type = RC_VALUE_TYPE_UNSIGNED;
  typed_value.value.u32 = value;
  rc_transform_memref_value(ref typed_value, size);
  ASSERT_NUM_EQUALS(typed_value.value.u32, expected);
    }

    static void test_transform_float(uint value, byte size, double expected)
    {
  rc_typed_value_t typed_value = default;
  typed_value.type = RC_VALUE_TYPE_UNSIGNED;
  typed_value.value.u32 = value;
  rc_transform_memref_value(ref typed_value, size);
  ASSERT_FLOAT_EQUALS(typed_value.value.f32, expected);
    }

    static double rc_round(double n)
    {
  return floor(n + 0.5);
    }

    static void test_transform_double32(uint value, byte size, double expected)
    {
  rc_typed_value_t typed_value = default;
  typed_value.type = RC_VALUE_TYPE_UNSIGNED;
  typed_value.value.u32 = value;
  rc_transform_memref_value(ref typed_value, size);


  if (fabs(expected) != 0.0) {
    double digits = floor(log10(fabs(expected))) + 1;
    double expected_pow = pow(10, 6 - digits);
    expected = rc_round(expected * expected_pow) / expected_pow;
    typed_value.value.f32 = (float)(rc_round(typed_value.value.f32 * expected_pow) / expected_pow);
  }

  ASSERT_FLOAT_EQUALS(typed_value.value.f32, expected);
    }

    static void test_transform_float_inf(uint value, byte size)
    {

  rc_typed_value_t typed_value = default;
  typed_value.type = RC_VALUE_TYPE_UNSIGNED;
  typed_value.value.u32 = value;
  rc_transform_memref_value(ref typed_value, size);

  if (typed_value.value.f32 < FLT_MAX) {

    ASSERT_FAIL("result of transform is not infinity");
  }
    }

    static void test_transform_float_nan(uint value, byte size)
    {

  rc_typed_value_t typed_value = default;
  typed_value.type = RC_VALUE_TYPE_UNSIGNED;
  typed_value.value.u32 = value;
  rc_transform_memref_value(ref typed_value, size);

  if (!float.IsNaN(typed_value.value.f32)) { // C: f32 == f32 (false only for NaN)

    ASSERT_FAIL("result of transform is not NaN");
  }
    }

    public static void test_transforms()
    {
  TEST("test_transform(0x12345678, RC_MEMSIZE_8_BITS, 0x00000078)", () => test_transform(0x12345678, RC_MEMSIZE_8_BITS, 0x00000078));
  TEST("test_transform(0x12345678, RC_MEMSIZE_16_BITS, 0x00005678)", () => test_transform(0x12345678, RC_MEMSIZE_16_BITS, 0x00005678));
  TEST("test_transform(0x12345678, RC_MEMSIZE_24_BITS, 0x00345678)", () => test_transform(0x12345678, RC_MEMSIZE_24_BITS, 0x00345678));
  TEST("test_transform(0x12345678, RC_MEMSIZE_32_BITS, 0x12345678)", () => test_transform(0x12345678, RC_MEMSIZE_32_BITS, 0x12345678));
  TEST("test_transform(0x12345678, RC_MEMSIZE_LOW, 0x00000008)", () => test_transform(0x12345678, RC_MEMSIZE_LOW, 0x00000008));
  TEST("test_transform(0x12345678, RC_MEMSIZE_HIGH, 0x00000007)", () => test_transform(0x12345678, RC_MEMSIZE_HIGH, 0x00000007));
  TEST("test_transform(0x12345678, RC_MEMSIZE_BITCOUNT, 0x00000004)", () => test_transform(0x12345678, RC_MEMSIZE_BITCOUNT, 0x00000004));
  TEST("test_transform(0x12345678, RC_MEMSIZE_16_BITS_BE, 0x00007856)", () => test_transform(0x12345678, RC_MEMSIZE_16_BITS_BE, 0x00007856));
  TEST("test_transform(0x12345678, RC_MEMSIZE_24_BITS_BE, 0x00785634)", () => test_transform(0x12345678, RC_MEMSIZE_24_BITS_BE, 0x00785634));
  TEST("test_transform(0x12345678, RC_MEMSIZE_32_BITS_BE, 0x78563412)", () => test_transform(0x12345678, RC_MEMSIZE_32_BITS_BE, 0x78563412));
  TEST("test_transform(0x00000001, RC_MEMSIZE_BIT_0, 0x00000001)", () => test_transform(0x00000001, RC_MEMSIZE_BIT_0, 0x00000001));
  TEST("test_transform(0x00000002, RC_MEMSIZE_BIT_1, 0x00000001)", () => test_transform(0x00000002, RC_MEMSIZE_BIT_1, 0x00000001));
  TEST("test_transform(0x00000004, RC_MEMSIZE_BIT_2, 0x00000001)", () => test_transform(0x00000004, RC_MEMSIZE_BIT_2, 0x00000001));
  TEST("test_transform(0x00000008, RC_MEMSIZE_BIT_3, 0x00000001)", () => test_transform(0x00000008, RC_MEMSIZE_BIT_3, 0x00000001));
  TEST("test_transform(0x00000010, RC_MEMSIZE_BIT_4, 0x00000001)", () => test_transform(0x00000010, RC_MEMSIZE_BIT_4, 0x00000001));
  TEST("test_transform(0x00000020, RC_MEMSIZE_BIT_5, 0x00000001)", () => test_transform(0x00000020, RC_MEMSIZE_BIT_5, 0x00000001));
  TEST("test_transform(0x00000040, RC_MEMSIZE_BIT_6, 0x00000001)", () => test_transform(0x00000040, RC_MEMSIZE_BIT_6, 0x00000001));
  TEST("test_transform(0x00000080, RC_MEMSIZE_BIT_7, 0x00000001)", () => test_transform(0x00000080, RC_MEMSIZE_BIT_7, 0x00000001));
  TEST("test_transform(0x000000FE, RC_MEMSIZE_BIT_0, 0x00000000)", () => test_transform(0x000000FE, RC_MEMSIZE_BIT_0, 0x00000000));
  TEST("test_transform(0x000000FD, RC_MEMSIZE_BIT_1, 0x00000000)", () => test_transform(0x000000FD, RC_MEMSIZE_BIT_1, 0x00000000));
  TEST("test_transform(0x000000FB, RC_MEMSIZE_BIT_2, 0x00000000)", () => test_transform(0x000000FB, RC_MEMSIZE_BIT_2, 0x00000000));
  TEST("test_transform(0x000000F7, RC_MEMSIZE_BIT_3, 0x00000000)", () => test_transform(0x000000F7, RC_MEMSIZE_BIT_3, 0x00000000));
  TEST("test_transform(0x000000EF, RC_MEMSIZE_BIT_4, 0x00000000)", () => test_transform(0x000000EF, RC_MEMSIZE_BIT_4, 0x00000000));
  TEST("test_transform(0x000000DF, RC_MEMSIZE_BIT_5, 0x00000000)", () => test_transform(0x000000DF, RC_MEMSIZE_BIT_5, 0x00000000));
  TEST("test_transform(0x000000BF, RC_MEMSIZE_BIT_6, 0x00000000)", () => test_transform(0x000000BF, RC_MEMSIZE_BIT_6, 0x00000000));
  TEST("test_transform(0x0000007F, RC_MEMSIZE_BIT_7, 0x00000000)", () => test_transform(0x0000007F, RC_MEMSIZE_BIT_7, 0x00000000));
  TEST("test_transform_float(0x3F800000, RC_MEMSIZE_FLOAT, 1.0)", () => test_transform_float(0x3F800000, RC_MEMSIZE_FLOAT, 1.0));
  TEST("test_transform_float(0x41460000, RC_MEMSIZE_FLOAT, 12.375)", () => test_transform_float(0x41460000, RC_MEMSIZE_FLOAT, 12.375));
  TEST("test_transform_float(0x42883EFA, RC_MEMSIZE_FLOAT, 68.123)", () => test_transform_float(0x42883EFA, RC_MEMSIZE_FLOAT, 68.123));
  TEST("test_transform_float(0x00000000, RC_MEMSIZE_FLOAT, 0.0)", () => test_transform_float(0x00000000, RC_MEMSIZE_FLOAT, 0.0));
  TEST("test_transform_float(0x80000000, RC_MEMSIZE_FLOAT, -0.0)", () => test_transform_float(0x80000000, RC_MEMSIZE_FLOAT, -0.0));
  TEST("test_transform_float(0xC0000000, RC_MEMSIZE_FLOAT, -2.0)", () => test_transform_float(0xC0000000, RC_MEMSIZE_FLOAT, -2.0));
  TEST("test_transform_float(0x40490FDB, RC_MEMSIZE_FLOAT, 3.14159274101257324)", () => test_transform_float(0x40490FDB, RC_MEMSIZE_FLOAT, 3.14159274101257324));
  TEST("test_transform_float(0x3EAAAAAB, RC_MEMSIZE_FLOAT, 0.333333334326744076)", () => test_transform_float(0x3EAAAAAB, RC_MEMSIZE_FLOAT, 0.333333334326744076));
  TEST("test_transform_float(0x429A4492, RC_MEMSIZE_FLOAT, 77.133926)", () => test_transform_float(0x429A4492, RC_MEMSIZE_FLOAT, 77.133926));
  TEST("test_transform_float(0x4350370A, RC_MEMSIZE_FLOAT, 208.214996)", () => test_transform_float(0x4350370A, RC_MEMSIZE_FLOAT, 208.214996));
  TEST("test_transform_float(0x45AE36E9, RC_MEMSIZE_FLOAT, 5574.863770)", () => test_transform_float(0x45AE36E9, RC_MEMSIZE_FLOAT, 5574.863770));
  TEST("test_transform_float(0x58635FA9, RC_MEMSIZE_FLOAT, 1000000000000000.0)", () => test_transform_float(0x58635FA9, RC_MEMSIZE_FLOAT, 1000000000000000.0));
  TEST("test_transform_float(0x24E69595, RC_MEMSIZE_FLOAT, 0.0000000000000001)", () => test_transform_float(0x24E69595, RC_MEMSIZE_FLOAT, 0.0000000000000001));
  TEST("test_transform_float(0x000042B4, RC_MEMSIZE_FLOAT, 2.39286e-41)", () => test_transform_float(0x000042B4, RC_MEMSIZE_FLOAT, 2.39286e-41));
  TEST("test_transform_float_inf(0x7F800000, RC_MEMSIZE_FLOAT)", () => test_transform_float_inf(0x7F800000, RC_MEMSIZE_FLOAT));
  TEST("test_transform_float_nan(0x7FFFFFFF, RC_MEMSIZE_FLOAT)", () => test_transform_float_nan(0x7FFFFFFF, RC_MEMSIZE_FLOAT));
  TEST("test_transform_double32(0x3FF00000, RC_MEMSIZE_DOUBLE32, 1.0)", () => test_transform_double32(0x3FF00000, RC_MEMSIZE_DOUBLE32, 1.0));
  TEST("test_transform_double32(0x4028C000, RC_MEMSIZE_DOUBLE32, 12.375)", () => test_transform_double32(0x4028C000, RC_MEMSIZE_DOUBLE32, 12.375));
  TEST("test_transform_double32(0x405107DF, RC_MEMSIZE_DOUBLE32, 68.123)", () => test_transform_double32(0x405107DF, RC_MEMSIZE_DOUBLE32, 68.123));
  TEST("test_transform_double32(0x00000000, RC_MEMSIZE_DOUBLE32, 0.0)", () => test_transform_double32(0x00000000, RC_MEMSIZE_DOUBLE32, 0.0));
  TEST("test_transform_double32(0x80000000, RC_MEMSIZE_DOUBLE32, -0.0)", () => test_transform_double32(0x80000000, RC_MEMSIZE_DOUBLE32, -0.0));
  TEST("test_transform_double32(0xC0000000, RC_MEMSIZE_DOUBLE32, -2.0)", () => test_transform_double32(0xC0000000, RC_MEMSIZE_DOUBLE32, -2.0));
  TEST("test_transform_double32(0x400921FB, RC_MEMSIZE_DOUBLE32, 3.14159274101257324)", () => test_transform_double32(0x400921FB, RC_MEMSIZE_DOUBLE32, 3.14159274101257324));
  TEST("test_transform_double32(0x3FD55555, RC_MEMSIZE_DOUBLE32, 0.333333334326744076)", () => test_transform_double32(0x3FD55555, RC_MEMSIZE_DOUBLE32, 0.333333334326744076));
  TEST("test_transform_double32(0x40534892, RC_MEMSIZE_DOUBLE32, 77.133926)", () => test_transform_double32(0x40534892, RC_MEMSIZE_DOUBLE32, 77.133926));
  TEST("test_transform_double32(0x406A06E1, RC_MEMSIZE_DOUBLE32, 208.214996)", () => test_transform_double32(0x406A06E1, RC_MEMSIZE_DOUBLE32, 208.214996));
  TEST("test_transform_double32(0x40B5C6DD, RC_MEMSIZE_DOUBLE32, 5574.863770)", () => test_transform_double32(0x40B5C6DD, RC_MEMSIZE_DOUBLE32, 5574.863770));
  TEST("test_transform_double32(0x430C6BF5, RC_MEMSIZE_DOUBLE32, 1000000000000000.0)", () => test_transform_double32(0x430C6BF5, RC_MEMSIZE_DOUBLE32, 1000000000000000.0));
  TEST("test_transform_double32(0x3C9CD2B2, RC_MEMSIZE_DOUBLE32, 0.0000000000000001)", () => test_transform_double32(0x3C9CD2B2, RC_MEMSIZE_DOUBLE32, 0.0000000000000001));
  TEST("test_transform_double32(0x3780AD01, RC_MEMSIZE_DOUBLE32, 2.39286e-41)", () => test_transform_double32(0x3780AD01, RC_MEMSIZE_DOUBLE32, 2.39286e-41));
  TEST("test_transform_double32(0x3FF3C0CA, RC_MEMSIZE_DOUBLE32, 1.234568)", () => test_transform_double32(0x3FF3C0CA, RC_MEMSIZE_DOUBLE32, 1.234568));
  TEST("test_transform_float_inf(0x7FF00000, RC_MEMSIZE_DOUBLE32)", () => test_transform_float_inf(0x7FF00000, RC_MEMSIZE_DOUBLE32));
  TEST("test_transform_float_nan(0x7FFFFFFF, RC_MEMSIZE_DOUBLE32)", () => test_transform_float_nan(0x7FFFFFFF, RC_MEMSIZE_DOUBLE32));
  TEST("test_transform_double32(0x000000C0, RC_MEMSIZE_DOUBLE32_BE, -2.0)", () => test_transform_double32(0x000000C0, RC_MEMSIZE_DOUBLE32_BE, -2.0));
  TEST("test_transform_double32(0x00003840, RC_MEMSIZE_DOUBLE32_BE, 24.0)", () => test_transform_double32(0x00003840, RC_MEMSIZE_DOUBLE32_BE, 24.0));
  TEST("test_transform_double32(0xCAC0F33F, RC_MEMSIZE_DOUBLE32_BE, 1.234568)", () => test_transform_double32(0xCAC0F33F, RC_MEMSIZE_DOUBLE32_BE, 1.234568));
  TEST("test_transform_double32(0xFB210940, RC_MEMSIZE_DOUBLE32_BE, 3.14159274101257324)", () => test_transform_double32(0xFB210940, RC_MEMSIZE_DOUBLE32_BE, 3.14159274101257324));
  TEST("test_transform_float(0x0000803F, RC_MEMSIZE_FLOAT_BE, 1.0)", () => test_transform_float(0x0000803F, RC_MEMSIZE_FLOAT_BE, 1.0));
  TEST("test_transform_float(0x00004641, RC_MEMSIZE_FLOAT_BE, 12.375)", () => test_transform_float(0x00004641, RC_MEMSIZE_FLOAT_BE, 12.375));
  TEST("test_transform_float(0xFA3E8842, RC_MEMSIZE_FLOAT_BE, 68.123)", () => test_transform_float(0xFA3E8842, RC_MEMSIZE_FLOAT_BE, 68.123));
  TEST("test_transform_float(0x00000000, RC_MEMSIZE_FLOAT_BE, 0.0)", () => test_transform_float(0x00000000, RC_MEMSIZE_FLOAT_BE, 0.0));
  TEST("test_transform_float(0x00000080, RC_MEMSIZE_FLOAT_BE, -0.0)", () => test_transform_float(0x00000080, RC_MEMSIZE_FLOAT_BE, -0.0));
  TEST("test_transform_float(0x000000C0, RC_MEMSIZE_FLOAT_BE, -2.0)", () => test_transform_float(0x000000C0, RC_MEMSIZE_FLOAT_BE, -2.0));
  TEST("test_transform_float(0xDB0F4940, RC_MEMSIZE_FLOAT_BE, 3.14159274101257324)", () => test_transform_float(0xDB0F4940, RC_MEMSIZE_FLOAT_BE, 3.14159274101257324));
  TEST("test_transform_float(0xABAAAA3E, RC_MEMSIZE_FLOAT_BE, 0.333333334326744076)", () => test_transform_float(0xABAAAA3E, RC_MEMSIZE_FLOAT_BE, 0.333333334326744076));
  TEST("test_transform_float(0x92449A42, RC_MEMSIZE_FLOAT_BE, 77.133926)", () => test_transform_float(0x92449A42, RC_MEMSIZE_FLOAT_BE, 77.133926));
  TEST("test_transform_float(0x0A375043, RC_MEMSIZE_FLOAT_BE, 208.214996)", () => test_transform_float(0x0A375043, RC_MEMSIZE_FLOAT_BE, 208.214996));
  TEST("test_transform_float(0xE936AE45, RC_MEMSIZE_FLOAT_BE, 5574.863770)", () => test_transform_float(0xE936AE45, RC_MEMSIZE_FLOAT_BE, 5574.863770));
  TEST("test_transform_float(0xA95F6358, RC_MEMSIZE_FLOAT_BE, 1000000000000000.0)", () => test_transform_float(0xA95F6358, RC_MEMSIZE_FLOAT_BE, 1000000000000000.0));
  TEST("test_transform_float(0x9595E624, RC_MEMSIZE_FLOAT_BE, 0.0000000000000001)", () => test_transform_float(0x9595E624, RC_MEMSIZE_FLOAT_BE, 0.0000000000000001));
  TEST("test_transform_float(0xB4420000, RC_MEMSIZE_FLOAT_BE, 2.39286e-41)", () => test_transform_float(0xB4420000, RC_MEMSIZE_FLOAT_BE, 2.39286e-41));
  TEST("test_transform_float_inf(0x0000807F, RC_MEMSIZE_FLOAT_BE)", () => test_transform_float_inf(0x0000807F, RC_MEMSIZE_FLOAT_BE));
  TEST("test_transform_float_nan(0xFFFFFF7F, RC_MEMSIZE_FLOAT_BE)", () => test_transform_float_nan(0xFFFFFF7F, RC_MEMSIZE_FLOAT_BE));
  TEST("test_transform_float(0x00000081, RC_MEMSIZE_MBF32, 1.0)", () => test_transform_float(0x00000081, RC_MEMSIZE_MBF32, 1.0));
  TEST("test_transform_float(0x00002084, RC_MEMSIZE_MBF32, 10.0)", () => test_transform_float(0x00002084, RC_MEMSIZE_MBF32, 10.0));
  TEST("test_transform_float(0x00004687, RC_MEMSIZE_MBF32, 99.0)", () => test_transform_float(0x00004687, RC_MEMSIZE_MBF32, 99.0));
  TEST("test_transform_float(0x00000000, RC_MEMSIZE_MBF32, 0.0)", () => test_transform_float(0x00000000, RC_MEMSIZE_MBF32, 0.0));
  TEST("test_transform_float(0x00000080, RC_MEMSIZE_MBF32, 0.5)", () => test_transform_float(0x00000080, RC_MEMSIZE_MBF32, 0.5));
  TEST("test_transform_float(0x00008082, RC_MEMSIZE_MBF32, -2.0)", () => test_transform_float(0x00008082, RC_MEMSIZE_MBF32, -2.0));
  TEST("test_transform_float(0xF3043581, RC_MEMSIZE_MBF32, 1.41421354)", () => test_transform_float(0xF3043581, RC_MEMSIZE_MBF32, 1.41421354));
  TEST("test_transform_float(0xDA0F4982, RC_MEMSIZE_MBF32, 3.14159256)", () => test_transform_float(0xDA0F4982, RC_MEMSIZE_MBF32, 3.14159256));
  TEST("test_transform_float(0xDB0F4983, RC_MEMSIZE_MBF32, 6.28318548)", () => test_transform_float(0xDB0F4983, RC_MEMSIZE_MBF32, 6.28318548));
  TEST("test_transform_float(0x81000000, RC_MEMSIZE_MBF32_LE, 1.0)", () => test_transform_float(0x81000000, RC_MEMSIZE_MBF32_LE, 1.0));
  TEST("test_transform_float(0x84200000, RC_MEMSIZE_MBF32_LE, 10.0)", () => test_transform_float(0x84200000, RC_MEMSIZE_MBF32_LE, 10.0));
  TEST("test_transform_float(0x87460000, RC_MEMSIZE_MBF32_LE, 99.0)", () => test_transform_float(0x87460000, RC_MEMSIZE_MBF32_LE, 99.0));
  TEST("test_transform_float(0x00000000, RC_MEMSIZE_MBF32_LE, 0.0)", () => test_transform_float(0x00000000, RC_MEMSIZE_MBF32_LE, 0.0));
  TEST("test_transform_float(0x80000000, RC_MEMSIZE_MBF32_LE, 0.5)", () => test_transform_float(0x80000000, RC_MEMSIZE_MBF32_LE, 0.5));
  TEST("test_transform_float(0x82800000, RC_MEMSIZE_MBF32_LE, -2.0)", () => test_transform_float(0x82800000, RC_MEMSIZE_MBF32_LE, -2.0));
  TEST("test_transform_float(0x813504F3, RC_MEMSIZE_MBF32_LE, 1.41421354)", () => test_transform_float(0x813504F3, RC_MEMSIZE_MBF32_LE, 1.41421354));
  TEST("test_transform_float(0x82490FDA, RC_MEMSIZE_MBF32_LE, 3.14159256)", () => test_transform_float(0x82490FDA, RC_MEMSIZE_MBF32_LE, 3.14159256));
  TEST("test_transform_float(0x83490FDB, RC_MEMSIZE_MBF32_LE, 6.28318548)", () => test_transform_float(0x83490FDB, RC_MEMSIZE_MBF32_LE, 6.28318548));
    }

    static int get_memref_count(rc_parse_state_t parse)
    {
  return rc_memrefs_count_memrefs(parse.memrefs) + rc_memrefs_count_modified_memrefs(parse.memrefs);
    }

    public static void test_allocate_shared_address()
    {
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();

  parse = new rc_parse_state_t(memrefs);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 1);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_16_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 2);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_LOW);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 3);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_BIT_2);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 4);

  rc_alloc_memref(parse, 2, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_16_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);

  rc_alloc_memref(parse, 1, RC_MEMSIZE_BIT_2);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);

  rc_alloc_memref(parse, 2, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);
    }

    public static void test_allocate_shared_address2()
    {
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_memref_t memref1 = null;
  rc_memref_t memref2 = null;
  rc_memref_t memref3 = null;
  rc_memref_t memref4 = null;
  rc_memref_t memref5 = null;
  rc_memref_t memrefX = null;

  parse = new rc_parse_state_t(memrefs);

  memref1 = rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(memref1.address, 1);
  ASSERT_NUM_EQUALS(memref1.value.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(memref1.value.memref_type, RC_MEMREF_TYPE_MEMREF);
  ASSERT_NUM_EQUALS(memref1.value.type, RC_VALUE_TYPE_UNSIGNED);
  ASSERT_NUM_EQUALS(memref1.value.value, 0);
  ASSERT_NUM_EQUALS(memref1.value.changed, 0);
  ASSERT_NUM_EQUALS(memref1.value.prior, 0);

  memref2 = rc_alloc_memref(parse, 1, RC_MEMSIZE_16_BITS);
  memref3 = rc_alloc_memref(parse, 1, RC_MEMSIZE_LOW);
  memref4 = rc_alloc_memref(parse, 1, RC_MEMSIZE_BIT_2);
  memref5 = rc_alloc_memref(parse, 2, RC_MEMSIZE_8_BITS);

  memrefX = rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  ASSERT_PTR_EQUALS(memrefX, memref1);

  memrefX = rc_alloc_memref(parse, 1, RC_MEMSIZE_16_BITS);
  ASSERT_PTR_EQUALS(memrefX, memref2);

  memrefX = rc_alloc_memref(parse, 1, RC_MEMSIZE_LOW);
  ASSERT_PTR_EQUALS(memrefX, memref3);

  memrefX = rc_alloc_memref(parse, 1, RC_MEMSIZE_BIT_2);
  ASSERT_PTR_EQUALS(memrefX, memref4);

  memrefX = rc_alloc_memref(parse, 2, RC_MEMSIZE_8_BITS);
  ASSERT_PTR_EQUALS(memrefX, memref5);
    }

    public static void test_allocate_shared_indirect_address()
    {
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_memref_t parent_memref1 = null;
  rc_memref_t parent_memref2 = null;
  rc_operand_t parent1 = default;
  rc_operand_t parent2 = default;
  rc_operand_t delta1 = default;
  rc_operand_t intermediate2 = default;
  rc_modified_memref_t child1 = null;
  rc_modified_memref_t child2 = null;
  rc_modified_memref_t child3 = null;
  rc_modified_memref_t child4 = null;
  rc_operand_t offset0 = default;
  rc_operand_t offset4 = default;
  rc_operand_set_const(ref offset0, 0);
  rc_operand_set_const(ref offset4, 4);

  parse = new rc_parse_state_t(memrefs);

  parent1.value.memref = parent_memref1 = rc_alloc_memref(parse, 88, RC_MEMSIZE_16_BITS);
  parent1.type = RC_OPERAND_ADDRESS;
  parent1.size = RC_MEMSIZE_16_BITS;
  parent2.value.memref = parent_memref2 = rc_alloc_memref(parse, 99, RC_MEMSIZE_16_BITS);
  parent2.type = RC_OPERAND_ADDRESS;
  parent2.size = RC_MEMSIZE_16_BITS;
  delta1.value.memref = parent_memref1;
  delta1.type = RC_OPERAND_DELTA;
  ASSERT_NUM_EQUALS(get_memref_count(parse), 2);

  child1 = rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent1, RC_OPERATOR_INDIRECT_READ, in offset0);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 3);


  child2 = rc_alloc_modified_memref(parse, RC_MEMSIZE_16_BITS, in parent1, RC_OPERATOR_INDIRECT_READ, in offset0);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 4);


  child3 = rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent2, RC_OPERATOR_INDIRECT_READ, in offset0);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 5);


  child4 = rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in delta1, RC_OPERATOR_INDIRECT_READ, in offset0);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 6);


  child4 = rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent1, RC_OPERATOR_INDIRECT_READ, in offset4);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 7);


  ASSERT_PTR_EQUALS(rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent1, RC_OPERATOR_INDIRECT_READ, in offset0), child1);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 7);


  ASSERT_PTR_EQUALS(rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent2, RC_OPERATOR_INDIRECT_READ, in offset0), child3);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 7);


  ASSERT_PTR_EQUALS(rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in parent1, RC_OPERATOR_INDIRECT_READ, in offset4), child4);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 7);


  intermediate2.value.memref = child2;
  intermediate2.type = RC_OPERAND_ADDRESS;
  intermediate2.size = RC_MEMSIZE_32_BITS;
  intermediate2.memref_access_type = RC_OPERAND_ADDRESS;
  child4 = rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in intermediate2, RC_OPERATOR_INDIRECT_READ, in offset0);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 8);

  ASSERT_PTR_EQUALS(rc_alloc_modified_memref(parse, RC_MEMSIZE_8_BITS, in intermediate2, RC_OPERATOR_INDIRECT_READ, in offset0), child4);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 8);
    }

    public static void test_sizing_mode_grow_buffer()
    {
  int i = default;
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();

  parse = new rc_parse_state_t(memrefs);


  for (i = 0; i < 100; i++) {
      rc_alloc_memref(parse, (uint)i, RC_MEMSIZE_8_BITS);
  }
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);


  rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);

  rc_alloc_memref(parse, 25, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);

  rc_alloc_memref(parse, 50, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);

  rc_alloc_memref(parse, 75, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);

  rc_alloc_memref(parse, 99, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(get_memref_count(parse), 100);
    }

    public static void test_update_memref_values()
    {
  rc_parse_state_t parse = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_memref_t memref1 = null;
  rc_memref_t memref2 = null;

  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  parse = new rc_parse_state_t(memrefs);

  memref1 = rc_alloc_memref(parse, 1, RC_MEMSIZE_8_BITS);
  memref2 = rc_alloc_memref(parse, 2, RC_MEMSIZE_8_BITS);

  rc_update_memref_values(memrefs, eval_state);

  ASSERT_NUM_EQUALS(memref1.value.value, 0x12);
  ASSERT_NUM_EQUALS(memref1.value.changed, 1);
  ASSERT_NUM_EQUALS(memref1.value.prior, 0);
  ASSERT_NUM_EQUALS(memref2.value.value, 0x34);
  ASSERT_NUM_EQUALS(memref2.value.changed, 1);
  ASSERT_NUM_EQUALS(memref2.value.prior, 0);

  ram[1] = (byte)(3);
  rc_update_memref_values(memrefs, eval_state);

  ASSERT_NUM_EQUALS(memref1.value.value, 3);
  ASSERT_NUM_EQUALS(memref1.value.changed, 1);
  ASSERT_NUM_EQUALS(memref1.value.prior, 0x12);
  ASSERT_NUM_EQUALS(memref2.value.value, 0x34);
  ASSERT_NUM_EQUALS(memref2.value.changed, 0);
  ASSERT_NUM_EQUALS(memref2.value.prior, 0);

  ram[1] = (byte)(5);
  rc_update_memref_values(memrefs, eval_state);

  ASSERT_NUM_EQUALS(memref1.value.value, 5);
  ASSERT_NUM_EQUALS(memref1.value.changed, 1);
  ASSERT_NUM_EQUALS(memref1.value.prior, 3);
  ASSERT_NUM_EQUALS(memref2.value.value, 0x34);
  ASSERT_NUM_EQUALS(memref2.value.changed, 0);
  ASSERT_NUM_EQUALS(memref2.value.prior, 0);

  ram[2] = (byte)(7);
  rc_update_memref_values(memrefs, eval_state);

  ASSERT_NUM_EQUALS(memref1.value.value, 5);
  ASSERT_NUM_EQUALS(memref1.value.changed, 0);
  ASSERT_NUM_EQUALS(memref1.value.prior, 3);
  ASSERT_NUM_EQUALS(memref2.value.value, 7);
  ASSERT_NUM_EQUALS(memref2.value.changed, 1);
  ASSERT_NUM_EQUALS(memref2.value.prior, 0x34);
    }

    public static void test_memref()
    {
  

  test_shared_masks();
  test_shared_sizes();
  test_transforms();

  TEST("test_allocate_shared_address", () => test_allocate_shared_address());
  TEST("test_allocate_shared_address2", () => test_allocate_shared_address2());
  TEST("test_allocate_shared_indirect_address", () => test_allocate_shared_indirect_address());

  TEST("test_sizing_mode_grow_buffer", () => test_sizing_mode_grow_buffer());
  TEST("test_update_memref_values", () => test_update_memref_values());
    }

}
