// Translated from rcheevos test_rc_operand.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_operand
{
    static void _assert_parse_operand(ref rc_operand_t self, object buffer, ref string memaddr)
    {
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  int ret = default;

  parse = new rc_parse_state_t(memrefs);
  ret = rc_parse_operand(ref self, ref memaddr, parse);

  ASSERT_NUM_GREATER_EQUALS(ret, 0);
  ASSERT_NUM_EQUALS(ch0(memaddr), 0);
    }

    static void _assert_operand(ref rc_operand_t self, byte expected_type, byte expected_size, uint expected_address)
    {
  ASSERT_NUM_EQUALS(expected_type, self.type);
  switch (expected_type) {
    case RC_OPERAND_ADDRESS:
    case RC_OPERAND_DELTA:
    case RC_OPERAND_PRIOR:
      ASSERT_NUM_EQUALS(expected_size, self.size);
      ASSERT_UNUM_EQUALS(expected_address, self.value.memref.address);
      break;

    case RC_OPERAND_CONST:
      ASSERT_UNUM_EQUALS(expected_address, self.value.num);
      break;
  }
    }

    static void test_parse_operand(string memaddr, byte expected_type, byte expected_size, uint expected_value)
    {
  char[] buffer = new char[256];
  rc_operand_t self = default;
  _assert_parse_operand(ref self, buffer, ref memaddr);
  _assert_operand(ref self, expected_type, expected_size, expected_value);
    }

    static void test_parse_operand_fp(string memaddr, byte expected_type, double expected_value)
    {
  char[] buffer = new char[256];
  rc_operand_t self = default;
  _assert_parse_operand(ref self, buffer, ref memaddr);

  ASSERT_NUM_EQUALS(expected_type, self.type);
  switch (expected_type) {
    case RC_OPERAND_CONST:
      ASSERT_DBL_EQUALS(expected_value, self.value.num);
      break;
    case RC_OPERAND_FP:
      ASSERT_DBL_EQUALS(expected_value, self.value.dbl);
      break;
  }
    }

    static void test_parse_error_operand(string memaddr, int valid_chars, int expected_error)
    {
  rc_operand_t self = default;
  rc_parse_state_t parse = null;
  int ret = default;
  string begin = memaddr;
  rc_memrefs_t memrefs = new rc_memrefs_t();

  parse = new rc_parse_state_t(memrefs);
  ret = rc_parse_operand(ref self, ref memaddr, parse);

  ASSERT_NUM_EQUALS(expected_error, ret);
  ASSERT_NUM_EQUALS(begin.Length - memaddr.Length, valid_chars);
    }

    static uint evaluate_operand(ref rc_operand_t op, memory_t memory, rc_memrefs_t memrefs)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  rc_typed_value_t value = default;

  eval_state = rc_init_eval_state(read_memory, memory);

  rc_update_memref_values(memrefs, eval_state);
  rc_evaluate_operand(ref value, op, eval_state);
  return value.value.u32;
    }

    static void test_evaluate_operand(string memaddr, memory_t memory, uint expected_value)
    {
  rc_operand_t self = default;
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[512];
  uint value = default;

  parse = new rc_parse_state_t(memrefs);
  rc_parse_operand(ref self, ref memaddr, parse);

  value = evaluate_operand(ref self, memory, memrefs);
  ASSERT_NUM_EQUALS(value, expected_value);
    }

    static float evaluate_operand_float(ref rc_operand_t op, memory_t memory, rc_memrefs_t memrefs)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  rc_typed_value_t value = default;

  eval_state = rc_init_eval_state(read_memory, memory);

  rc_update_memref_values(memrefs, eval_state);
  rc_evaluate_operand(ref value, op, eval_state);
  return value.value.f32;
    }

    static void test_evaluate_operand_float(string memaddr, memory_t memory, double expected_value)
    {
  rc_operand_t self = default;
  rc_parse_state_t parse = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[512];
  float value = default;

  parse = new rc_parse_state_t(memrefs);
  rc_parse_operand(ref self, ref memaddr, parse);

  value = evaluate_operand_float(ref self, memory, memrefs);
  ASSERT_FLOAT_EQUALS(value, expected_value);
    }

    public static void test_parse_memory_references()
    {

  TEST("test_parse_operand(\"0xH1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("0xH1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xH1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("0xH1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"0x 1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("0x 1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"0x1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("0x1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xW1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS, 0x1234U)", () => test_parse_operand("0xW1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xX1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("0xX1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xL1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("0xL1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"0xU1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("0xU1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"0xM1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("0xM1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"0xN1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("0xN1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"0xO1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("0xO1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"0xP1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("0xP1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"0xQ1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("0xQ1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"0xR1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("0xR1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"0xS1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("0xS1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"0xT1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("0xT1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_7, 0x1234U));
  TEST("test_parse_operand(\"0xK1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BITCOUNT, 0x1234U)", () => test_parse_operand("0xK1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BITCOUNT, 0x1234U));
  TEST("test_parse_operand(\"0xI1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("0xI1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"0xJ1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("0xJ1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"0xG1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("0xG1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"fF1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("fF1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"fB1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("fB1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"fM1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("fM1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"fL1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("fL1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"0Xh1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("0Xh1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xx1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("0xx1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"0xl1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("0xl1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"0xu1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("0xu1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"0xm1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("0xm1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"0xn1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("0xn1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"0xo1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("0xo1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"0xp1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("0xp1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"0xq1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("0xq1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"0xr1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("0xr1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"0xs1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("0xs1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"0xt1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("0xt1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BIT_7, 0x1234U));
  TEST("test_parse_operand(\"0xk1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_BITCOUNT, 0x1234U)", () => test_parse_operand("0xk1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_BITCOUNT, 0x1234U));
  TEST("test_parse_operand(\"0xi1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("0xi1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"0xj1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("0xj1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"0xg1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("0xg1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"ff1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("ff1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"fb1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("fb1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"fm1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("fm1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"fl1234\", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("fl1234", RC_OPERAND_ADDRESS, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"0xH0000\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x0000U)", () => test_parse_operand("0xH0000", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x0000U));
  TEST("test_parse_operand(\"0xH12345678\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x12345678U)", () => test_parse_operand("0xH12345678", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x12345678U));
  TEST("test_parse_operand(\"0xHABCD\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("0xHABCD", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"0xhabcd\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("0xhabcd", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"fFABCD\", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0xABCDU)", () => test_parse_operand("fFABCD", RC_OPERAND_ADDRESS, RC_MEMSIZE_FLOAT, 0xABCDU));
  TEST("test_parse_error_operand(\"0x0xH1234\", 0, RC_INVALID_MEMORY_OPERAND)", () => test_parse_error_operand("0x0xH1234", 0, RC_INVALID_MEMORY_OPERAND));
    }

    public static void test_parse_delta_memory_references()
    {

  TEST("test_parse_operand(\"d0xH1234\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("d0xH1234", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0x 1234\", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("d0x 1234", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0x1234\", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("d0x1234", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0xW1234\", RC_OPERAND_DELTA, RC_MEMSIZE_24_BITS, 0x1234U)", () => test_parse_operand("d0xW1234", RC_OPERAND_DELTA, RC_MEMSIZE_24_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0xX1234\", RC_OPERAND_DELTA, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("d0xX1234", RC_OPERAND_DELTA, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0xL1234\", RC_OPERAND_DELTA, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("d0xL1234", RC_OPERAND_DELTA, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"d0xU1234\", RC_OPERAND_DELTA, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("d0xU1234", RC_OPERAND_DELTA, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"d0xM1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("d0xM1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"d0xN1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("d0xN1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"d0xO1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("d0xO1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"d0xP1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("d0xP1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"d0xQ1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("d0xQ1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"d0xR1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("d0xR1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"d0xS1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("d0xS1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"d0xT1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("d0xT1234", RC_OPERAND_DELTA, RC_MEMSIZE_BIT_7, 0x1234U));
  TEST("test_parse_operand(\"d0xK1234\", RC_OPERAND_DELTA, RC_MEMSIZE_BITCOUNT, 0x1234U)", () => test_parse_operand("d0xK1234", RC_OPERAND_DELTA, RC_MEMSIZE_BITCOUNT, 0x1234U));
  TEST("test_parse_operand(\"d0xI1234\", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("d0xI1234", RC_OPERAND_DELTA, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"d0xJ1234\", RC_OPERAND_DELTA, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("d0xJ1234", RC_OPERAND_DELTA, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"d0xG1234\", RC_OPERAND_DELTA, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("d0xG1234", RC_OPERAND_DELTA, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"dfF1234\", RC_OPERAND_DELTA, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("dfF1234", RC_OPERAND_DELTA, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"dfB1234\", RC_OPERAND_DELTA, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("dfB1234", RC_OPERAND_DELTA, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"dfM1234\", RC_OPERAND_DELTA, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("dfM1234", RC_OPERAND_DELTA, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"dfL1234\", RC_OPERAND_DELTA, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("dfL1234", RC_OPERAND_DELTA, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"D0Xh1234\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("D0Xh1234", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"d0xH0000\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x0000U)", () => test_parse_operand("d0xH0000", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x0000U));
  TEST("test_parse_operand(\"d0xH12345678\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x12345678U)", () => test_parse_operand("d0xH12345678", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0x12345678U));
  TEST("test_parse_operand(\"d0xHABCD\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("d0xHABCD", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"d0xhabcd\", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("d0xhabcd", RC_OPERAND_DELTA, RC_MEMSIZE_8_BITS, 0xABCDU));
    }

    public static void test_parse_prior_memory_references()
    {

  TEST("test_parse_operand(\"p0xH1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("p0xH1234", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0x 1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("p0x 1234", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0x1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("p0x1234", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0xW1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_24_BITS, 0x1234U)", () => test_parse_operand("p0xW1234", RC_OPERAND_PRIOR, RC_MEMSIZE_24_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0xX1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("p0xX1234", RC_OPERAND_PRIOR, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0xL1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("p0xL1234", RC_OPERAND_PRIOR, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"p0xU1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("p0xU1234", RC_OPERAND_PRIOR, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"p0xM1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("p0xM1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"p0xN1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("p0xN1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"p0xO1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("p0xO1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"p0xP1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("p0xP1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"p0xQ1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("p0xQ1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"p0xR1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("p0xR1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"p0xS1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("p0xS1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"p0xT1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("p0xT1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BIT_7, 0x1234U));
  TEST("test_parse_operand(\"p0xK1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_BITCOUNT, 0x1234U)", () => test_parse_operand("p0xK1234", RC_OPERAND_PRIOR, RC_MEMSIZE_BITCOUNT, 0x1234U));
  TEST("test_parse_operand(\"p0xI1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("p0xI1234", RC_OPERAND_PRIOR, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"p0xJ1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("p0xJ1234", RC_OPERAND_PRIOR, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"p0xG1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("p0xG1234", RC_OPERAND_PRIOR, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"pfF1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("pfF1234", RC_OPERAND_PRIOR, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"pfB1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("pfB1234", RC_OPERAND_PRIOR, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"pfM1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("pfM1234", RC_OPERAND_PRIOR, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"pfL1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("pfL1234", RC_OPERAND_PRIOR, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"P0Xh1234\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("P0Xh1234", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"p0xH0000\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x0000U)", () => test_parse_operand("p0xH0000", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x0000U));
  TEST("test_parse_operand(\"p0xH12345678\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x12345678U)", () => test_parse_operand("p0xH12345678", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0x12345678U));
  TEST("test_parse_operand(\"p0xHABCD\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("p0xHABCD", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"p0xhabcd\", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("p0xhabcd", RC_OPERAND_PRIOR, RC_MEMSIZE_8_BITS, 0xABCDU));
    }

    public static void test_parse_bcd_memory_references()
    {

  TEST("test_parse_operand(\"b0xH1234\", RC_OPERAND_BCD, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("b0xH1234", RC_OPERAND_BCD, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"b0x 1234\", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("b0x 1234", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"b0x1234\", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("b0x1234", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"b0xW1234\", RC_OPERAND_BCD, RC_MEMSIZE_24_BITS, 0x1234U)", () => test_parse_operand("b0xW1234", RC_OPERAND_BCD, RC_MEMSIZE_24_BITS, 0x1234U));
  TEST("test_parse_operand(\"b0xX1234\", RC_OPERAND_BCD, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("b0xX1234", RC_OPERAND_BCD, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"b0xI1234\", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("b0xI1234", RC_OPERAND_BCD, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"b0xJ1234\", RC_OPERAND_BCD, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("b0xJ1234", RC_OPERAND_BCD, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"b0xG1234\", RC_OPERAND_BCD, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("b0xG1234", RC_OPERAND_BCD, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"bfF1234\", RC_OPERAND_BCD, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("bfF1234", RC_OPERAND_BCD, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"bfB1234\", RC_OPERAND_BCD, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("bfB1234", RC_OPERAND_BCD, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"bfM1234\", RC_OPERAND_BCD, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("bfM1234", RC_OPERAND_BCD, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"bfL1234\", RC_OPERAND_BCD, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("bfL1234", RC_OPERAND_BCD, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"b0xL1234\", RC_OPERAND_BCD, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("b0xL1234", RC_OPERAND_BCD, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"b0xU1234\", RC_OPERAND_BCD, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("b0xU1234", RC_OPERAND_BCD, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"b0xM1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("b0xM1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"b0xN1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("b0xN1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"b0xO1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("b0xO1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"b0xP1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("b0xP1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"b0xQ1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("b0xQ1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"b0xR1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("b0xR1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"b0xS1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("b0xS1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"b0xT1234\", RC_OPERAND_BCD, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("b0xT1234", RC_OPERAND_BCD, RC_MEMSIZE_BIT_7, 0x1234U));
    }

    public static void test_parse_inverted_memory_references()
    {
  TEST("test_parse_operand(\"~0xH1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_8_BITS, 0x1234U)", () => test_parse_operand("~0xH1234", RC_OPERAND_INVERTED, RC_MEMSIZE_8_BITS, 0x1234U));
  TEST("test_parse_operand(\"~0x 1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("~0x 1234", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"~0x1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS, 0x1234U)", () => test_parse_operand("~0x1234", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS, 0x1234U));
  TEST("test_parse_operand(\"~0xW1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_24_BITS, 0x1234U)", () => test_parse_operand("~0xW1234", RC_OPERAND_INVERTED, RC_MEMSIZE_24_BITS, 0x1234U));
  TEST("test_parse_operand(\"~0xX1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_32_BITS, 0x1234U)", () => test_parse_operand("~0xX1234", RC_OPERAND_INVERTED, RC_MEMSIZE_32_BITS, 0x1234U));
  TEST("test_parse_operand(\"~0xI1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS_BE, 0x1234U)", () => test_parse_operand("~0xI1234", RC_OPERAND_INVERTED, RC_MEMSIZE_16_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"~0xJ1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_24_BITS_BE, 0x1234U)", () => test_parse_operand("~0xJ1234", RC_OPERAND_INVERTED, RC_MEMSIZE_24_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"~0xG1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_32_BITS_BE, 0x1234U)", () => test_parse_operand("~0xG1234", RC_OPERAND_INVERTED, RC_MEMSIZE_32_BITS_BE, 0x1234U));
  TEST("test_parse_operand(\"~fF1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_FLOAT, 0x1234U)", () => test_parse_operand("~fF1234", RC_OPERAND_INVERTED, RC_MEMSIZE_FLOAT, 0x1234U));
  TEST("test_parse_operand(\"~fB1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_FLOAT_BE, 0x1234U)", () => test_parse_operand("~fB1234", RC_OPERAND_INVERTED, RC_MEMSIZE_FLOAT_BE, 0x1234U));
  TEST("test_parse_operand(\"~fM1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_MBF32, 0x1234U)", () => test_parse_operand("~fM1234", RC_OPERAND_INVERTED, RC_MEMSIZE_MBF32, 0x1234U));
  TEST("test_parse_operand(\"~fL1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_MBF32_LE, 0x1234U)", () => test_parse_operand("~fL1234", RC_OPERAND_INVERTED, RC_MEMSIZE_MBF32_LE, 0x1234U));
  TEST("test_parse_operand(\"~0xL1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_LOW, 0x1234U)", () => test_parse_operand("~0xL1234", RC_OPERAND_INVERTED, RC_MEMSIZE_LOW, 0x1234U));
  TEST("test_parse_operand(\"~0xU1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_HIGH, 0x1234U)", () => test_parse_operand("~0xU1234", RC_OPERAND_INVERTED, RC_MEMSIZE_HIGH, 0x1234U));
  TEST("test_parse_operand(\"~0xM1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_0, 0x1234U)", () => test_parse_operand("~0xM1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_0, 0x1234U));
  TEST("test_parse_operand(\"~0xN1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_1, 0x1234U)", () => test_parse_operand("~0xN1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_1, 0x1234U));
  TEST("test_parse_operand(\"~0xO1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_2, 0x1234U)", () => test_parse_operand("~0xO1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_2, 0x1234U));
  TEST("test_parse_operand(\"~0xP1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_3, 0x1234U)", () => test_parse_operand("~0xP1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_3, 0x1234U));
  TEST("test_parse_operand(\"~0xQ1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_4, 0x1234U)", () => test_parse_operand("~0xQ1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_4, 0x1234U));
  TEST("test_parse_operand(\"~0xR1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_5, 0x1234U)", () => test_parse_operand("~0xR1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_5, 0x1234U));
  TEST("test_parse_operand(\"~0xS1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_6, 0x1234U)", () => test_parse_operand("~0xS1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_6, 0x1234U));
  TEST("test_parse_operand(\"~0xT1234\", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_7, 0x1234U)", () => test_parse_operand("~0xT1234", RC_OPERAND_INVERTED, RC_MEMSIZE_BIT_7, 0x1234U));
    }

    public static void test_parse_unsigned_values()
    {


  TEST("test_parse_operand(\"123\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123U)", () => test_parse_operand("123", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123U));
  TEST("test_parse_operand(\"123456\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123456U)", () => test_parse_operand("123456", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123456U));
  TEST("test_parse_operand(\"0\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0U)", () => test_parse_operand("0", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0U));
  TEST("test_parse_operand(\"0000000000\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0U)", () => test_parse_operand("0000000000", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0U));
  TEST("test_parse_operand(\"0123456\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123456U)", () => test_parse_operand("0123456", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 123456U));
  TEST("test_parse_operand(\"4294967295\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U)", () => test_parse_operand("4294967295", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U));
  TEST("test_parse_operand(\"4294967296\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U)", () => test_parse_operand("4294967296", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U));
    }

    public static void test_parse_signed_values()
    {

  TEST("test_parse_operand(\"v100\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 100)", () => test_parse_operand("v100", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 100));
  TEST("test_parse_operand(\"V100\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 100)", () => test_parse_operand("V100", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 100));
  TEST("test_parse_operand(\"V+1\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 1)", () => test_parse_operand("V+1", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 1));
  TEST("test_parse_operand(\"V-1\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xFFFFFFFFU)", () => test_parse_operand("V-1", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xFFFFFFFFU));
  TEST("test_parse_operand(\"V-2\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xFFFFFFFEU)", () => test_parse_operand("V-2", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xFFFFFFFEU));
  TEST("test_parse_operand(\"V9876543210\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x7FFFFFFFU)", () => test_parse_operand("V9876543210", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x7FFFFFFFU));
  TEST("test_parse_operand(\"V-9876543210\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x80000001U)", () => test_parse_operand("V-9876543210", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x80000001U));
  TEST("test_parse_operand(\"-1\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U)", () => test_parse_operand("-1", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U));
  TEST("test_parse_operand(\"+1\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 1)", () => test_parse_operand("+1", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 1));
  TEST("test_parse_operand(\"+9876543210\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x7FFFFFFFU)", () => test_parse_operand("+9876543210", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x7FFFFFFFU));
  TEST("test_parse_operand(\"-9876543210\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x80000001U)", () => test_parse_operand("-9876543210", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x80000001U));
  TEST("test_parse_error_operand(\"v\", 0, RC_INVALID_CONST_OPERAND)", () => test_parse_error_operand("v", 0, RC_INVALID_CONST_OPERAND));
  TEST("test_parse_error_operand(\"vabcd\", 0, RC_INVALID_CONST_OPERAND)", () => test_parse_error_operand("vabcd", 0, RC_INVALID_CONST_OPERAND));
    }

    public static void test_parse_hex_values()
    {

  TEST("test_parse_operand(\"H123\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x123U)", () => test_parse_operand("H123", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x123U));
  TEST("test_parse_operand(\"HABCD\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("HABCD", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"h123\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x123U)", () => test_parse_operand("h123", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0x123U));
  TEST("test_parse_operand(\"habcd\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xABCDU)", () => test_parse_operand("habcd", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0xABCDU));
  TEST("test_parse_operand(\"HFFFFFFFF\", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U)", () => test_parse_operand("HFFFFFFFF", RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 4294967295U));
  TEST("test_parse_error_operand(\"H\", 0, RC_INVALID_CONST_OPERAND)", () => test_parse_error_operand("H", 0, RC_INVALID_CONST_OPERAND));
  TEST("test_parse_error_operand(\"h\", 0, RC_INVALID_CONST_OPERAND)", () => test_parse_error_operand("h", 0, RC_INVALID_CONST_OPERAND));
  TEST("test_parse_error_operand(\"H0x1234\", 0, RC_INVALID_CONST_OPERAND)", () => test_parse_error_operand("H0x1234", 0, RC_INVALID_CONST_OPERAND));
  TEST("test_parse_error_operand(\"ABCD\", 0, RC_INVALID_MEMORY_OPERAND)", () => test_parse_error_operand("ABCD", 0, RC_INVALID_MEMORY_OPERAND));
  TEST("test_parse_operand(\"0x123\", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x123U)", () => test_parse_operand("0x123", RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x123U));
    }

    public static void test_parse_float_values()
    {

  TEST("test_parse_operand_fp(\"f0.5\", RC_OPERAND_FP, 0.5)", () => test_parse_operand_fp("f0.5", RC_OPERAND_FP, 0.5));
  TEST("test_parse_operand_fp(\"F0.5\", RC_OPERAND_FP, 0.5)", () => test_parse_operand_fp("F0.5", RC_OPERAND_FP, 0.5));
  TEST("test_parse_operand_fp(\"f+0.5\", RC_OPERAND_FP, 0.5)", () => test_parse_operand_fp("f+0.5", RC_OPERAND_FP, 0.5));
  TEST("test_parse_operand_fp(\"f-0.5\", RC_OPERAND_FP, -0.5)", () => test_parse_operand_fp("f-0.5", RC_OPERAND_FP, -0.5));
  TEST("test_parse_operand_fp(\"f1.0\", RC_OPERAND_FP, 1.0)", () => test_parse_operand_fp("f1.0", RC_OPERAND_FP, 1.0));
  TEST("test_parse_operand_fp(\"f1.000000\", RC_OPERAND_FP, 1.0)", () => test_parse_operand_fp("f1.000000", RC_OPERAND_FP, 1.0));
  TEST("test_parse_operand_fp(\"f1.000001\", RC_OPERAND_FP, 1.000001)", () => test_parse_operand_fp("f1.000001", RC_OPERAND_FP, 1.000001));
  TEST("test_parse_operand_fp(\"f1\", RC_OPERAND_CONST, 1.0)", () => test_parse_operand_fp("f1", RC_OPERAND_CONST, 1.0));
  TEST("test_parse_operand_fp(\"f0.666666\", RC_OPERAND_FP, 0.666666)", () => test_parse_operand_fp("f0.666666", RC_OPERAND_FP, 0.666666));
  TEST("test_parse_operand_fp(\"f0.001\", RC_OPERAND_FP, 0.001)", () => test_parse_operand_fp("f0.001", RC_OPERAND_FP, 0.001));
  TEST("test_parse_operand_fp(\"f0.100\", RC_OPERAND_FP, 0.1)", () => test_parse_operand_fp("f0.100", RC_OPERAND_FP, 0.1));
  TEST("test_parse_operand_fp(\"f.12345\", RC_OPERAND_FP, 0.12345)", () => test_parse_operand_fp("f.12345", RC_OPERAND_FP, 0.12345));
  TEST("test_parse_error_operand(\"f\", 0, RC_INVALID_FP_OPERAND)", () => test_parse_error_operand("f", 0, RC_INVALID_FP_OPERAND));
  TEST("test_parse_error_operand(\"fabcd\", 0, RC_INVALID_FP_OPERAND)", () => test_parse_error_operand("fabcd", 0, RC_INVALID_FP_OPERAND));
  TEST("test_parse_error_operand(\"f1d\", 2, RC_OK)", () => test_parse_error_operand("f1d", 2, RC_OK));
  TEST("test_parse_error_operand(\"f1.d\", 0, RC_INVALID_FP_OPERAND)", () => test_parse_error_operand("f1.d", 0, RC_INVALID_FP_OPERAND));
  TEST("test_parse_error_operand(\"f1..0\", 0, RC_INVALID_FP_OPERAND)", () => test_parse_error_operand("f1..0", 0, RC_INVALID_FP_OPERAND));
  TEST("test_parse_error_operand(\"f1,23\", 2, RC_OK)", () => test_parse_error_operand("f1,23", 2, RC_OK));
  TEST("test_parse_error_operand(\"f-1,23\", 3, RC_OK)", () => test_parse_error_operand("f-1,23", 3, RC_OK));
  TEST("test_parse_error_operand(\"0.5\", 1, RC_OK)", () => test_parse_error_operand("0.5", 1, RC_OK));
  TEST("test_parse_error_operand(\"-0.5\", 2, RC_OK)", () => test_parse_error_operand("-0.5", 2, RC_OK));
    }

    public static void test_evaluate_memory_references()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  memory.ram = ram;
  memory.size = (int)(ram.Length);


  TEST("test_evaluate_operand(\"0\", memory, 0x00U)", () => test_evaluate_operand("0", memory, 0x00U));
  TEST("test_evaluate_operand(\"0xh0\", memory, 0x00U)", () => test_evaluate_operand("0xh0", memory, 0x00U));
  TEST("test_evaluate_operand(\"0xh1\", memory, 0x12U)", () => test_evaluate_operand("0xh1", memory, 0x12U));
  TEST("test_evaluate_operand(\"0xh4\", memory, 0x56U)", () => test_evaluate_operand("0xh4", memory, 0x56U));
  TEST("test_evaluate_operand(\"0xh5\", memory, 0x00U)", () => test_evaluate_operand("0xh5", memory, 0x00U));
  TEST("test_evaluate_operand(\"~0xh4\", memory, 0xA9U)", () => test_evaluate_operand("~0xh4", memory, 0xA9U));
  TEST("test_evaluate_operand(\"0x 0\", memory, 0x1200U)", () => test_evaluate_operand("0x 0", memory, 0x1200U));
  TEST("test_evaluate_operand(\"0x 3\", memory, 0x56ABU)", () => test_evaluate_operand("0x 3", memory, 0x56ABU));
  TEST("test_evaluate_operand(\"0x 4\", memory, 0x0056U)", () => test_evaluate_operand("0x 4", memory, 0x0056U));
  TEST("test_evaluate_operand(\"~0x 3\", memory, 0xA954U)", () => test_evaluate_operand("~0x 3", memory, 0xA954U));
  TEST("test_evaluate_operand(\"0xw0\", memory, 0x341200U)", () => test_evaluate_operand("0xw0", memory, 0x341200U));
  TEST("test_evaluate_operand(\"0xw2\", memory, 0x56AB34U)", () => test_evaluate_operand("0xw2", memory, 0x56AB34U));
  TEST("test_evaluate_operand(\"0xw3\", memory, 0x0056ABU)", () => test_evaluate_operand("0xw3", memory, 0x0056ABU));
  TEST("test_evaluate_operand(\"~0xw2\", memory, 0xA954CBU)", () => test_evaluate_operand("~0xw2", memory, 0xA954CBU));
  TEST("test_evaluate_operand(\"0xx0\", memory, 0xAB341200U)", () => test_evaluate_operand("0xx0", memory, 0xAB341200U));
  TEST("test_evaluate_operand(\"0xx1\", memory, 0x56AB3412U)", () => test_evaluate_operand("0xx1", memory, 0x56AB3412U));
  TEST("test_evaluate_operand(\"0xx3\", memory, 0x000056ABU)", () => test_evaluate_operand("0xx3", memory, 0x000056ABU));
  TEST("test_evaluate_operand(\"~0xx1\", memory, 0xA954CBEDU)", () => test_evaluate_operand("~0xx1", memory, 0xA954CBEDU));
  TEST("test_evaluate_operand(\"~0xx3\", memory, 0xFFFFA954U)", () => test_evaluate_operand("~0xx3", memory, 0xFFFFA954U));
  TEST("test_evaluate_operand(\"0xi0\", memory, 0x0012U)", () => test_evaluate_operand("0xi0", memory, 0x0012U));
  TEST("test_evaluate_operand(\"0xi3\", memory, 0xAB56U)", () => test_evaluate_operand("0xi3", memory, 0xAB56U));
  TEST("test_evaluate_operand(\"0xi4\", memory, 0x5600U)", () => test_evaluate_operand("0xi4", memory, 0x5600U));
  TEST("test_evaluate_operand(\"~0xi3\", memory, 0x54A9U)", () => test_evaluate_operand("~0xi3", memory, 0x54A9U));
  TEST("test_evaluate_operand(\"0xj0\", memory, 0x001234U)", () => test_evaluate_operand("0xj0", memory, 0x001234U));
  TEST("test_evaluate_operand(\"0xj1\", memory, 0x1234ABU)", () => test_evaluate_operand("0xj1", memory, 0x1234ABU));
  TEST("test_evaluate_operand(\"0xj3\", memory, 0xAB5600U)", () => test_evaluate_operand("0xj3", memory, 0xAB5600U));
  TEST("test_evaluate_operand(\"~0xj1\", memory, 0xEDCB54U)", () => test_evaluate_operand("~0xj1", memory, 0xEDCB54U));
  TEST("test_evaluate_operand(\"~0xj3\", memory, 0x54A9FFU)", () => test_evaluate_operand("~0xj3", memory, 0x54A9FFU));
  TEST("test_evaluate_operand(\"0xg0\", memory, 0x001234ABU)", () => test_evaluate_operand("0xg0", memory, 0x001234ABU));
  TEST("test_evaluate_operand(\"0xg1\", memory, 0x1234AB56U)", () => test_evaluate_operand("0xg1", memory, 0x1234AB56U));
  TEST("test_evaluate_operand(\"0xg3\", memory, 0xAB560000U)", () => test_evaluate_operand("0xg3", memory, 0xAB560000U));
  TEST("test_evaluate_operand(\"~0xg1\", memory, 0xEDCB54A9U)", () => test_evaluate_operand("~0xg1", memory, 0xEDCB54A9U));
  TEST("test_evaluate_operand(\"~0xg3\", memory, 0x54A9FFFFU)", () => test_evaluate_operand("~0xg3", memory, 0x54A9FFFFU));
  TEST("test_evaluate_operand(\"0xu0\", memory, 0x0U)", () => test_evaluate_operand("0xu0", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xu1\", memory, 0x1U)", () => test_evaluate_operand("0xu1", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xu4\", memory, 0x5U)", () => test_evaluate_operand("0xu4", memory, 0x5U));
  TEST("test_evaluate_operand(\"0xu5\", memory, 0x0U)", () => test_evaluate_operand("0xu5", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xu4\", memory, 0xAU)", () => test_evaluate_operand("~0xu4", memory, 0xAU));
  TEST("test_evaluate_operand(\"0xl0\", memory, 0x0U)", () => test_evaluate_operand("0xl0", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xl1\", memory, 0x2U)", () => test_evaluate_operand("0xl1", memory, 0x2U));
  TEST("test_evaluate_operand(\"0xl4\", memory, 0x6U)", () => test_evaluate_operand("0xl4", memory, 0x6U));
  TEST("test_evaluate_operand(\"0xl5\", memory, 0x0U)", () => test_evaluate_operand("0xl5", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xl4\", memory, 0x9U)", () => test_evaluate_operand("~0xl4", memory, 0x9U));
  TEST("test_evaluate_operand(\"0xm0\", memory, 0x0U)", () => test_evaluate_operand("0xm0", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xm3\", memory, 0x1U)", () => test_evaluate_operand("0xm3", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xn3\", memory, 0x1U)", () => test_evaluate_operand("0xn3", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xo3\", memory, 0x0U)", () => test_evaluate_operand("0xo3", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xp3\", memory, 0x1U)", () => test_evaluate_operand("0xp3", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xq3\", memory, 0x0U)", () => test_evaluate_operand("0xq3", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xr3\", memory, 0x1U)", () => test_evaluate_operand("0xr3", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xs3\", memory, 0x0U)", () => test_evaluate_operand("0xs3", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xt3\", memory, 0x1U)", () => test_evaluate_operand("0xt3", memory, 0x1U));
  TEST("test_evaluate_operand(\"0xm5\", memory, 0x0U)", () => test_evaluate_operand("0xm5", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xm0\", memory, 0x1U)", () => test_evaluate_operand("~0xm0", memory, 0x1U));
  TEST("test_evaluate_operand(\"~0xm3\", memory, 0x0U)", () => test_evaluate_operand("~0xm3", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xn3\", memory, 0x0U)", () => test_evaluate_operand("~0xn3", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xo3\", memory, 0x1U)", () => test_evaluate_operand("~0xo3", memory, 0x1U));
  TEST("test_evaluate_operand(\"~0xp3\", memory, 0x0U)", () => test_evaluate_operand("~0xp3", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xq3\", memory, 0x1U)", () => test_evaluate_operand("~0xq3", memory, 0x1U));
  TEST("test_evaluate_operand(\"~0xr3\", memory, 0x0U)", () => test_evaluate_operand("~0xr3", memory, 0x0U));
  TEST("test_evaluate_operand(\"~0xs3\", memory, 0x1U)", () => test_evaluate_operand("~0xs3", memory, 0x1U));
  TEST("test_evaluate_operand(\"~0xt3\", memory, 0x0U)", () => test_evaluate_operand("~0xt3", memory, 0x0U));
  TEST("test_evaluate_operand(\"0xk00\", memory, 0U)", () => test_evaluate_operand("0xk00", memory, 0U));
  TEST("test_evaluate_operand(\"0xk01\", memory, 2U)", () => test_evaluate_operand("0xk01", memory, 2U));
  TEST("test_evaluate_operand(\"0xk02\", memory, 3U)", () => test_evaluate_operand("0xk02", memory, 3U));
  TEST("test_evaluate_operand(\"0xk03\", memory, 5U)", () => test_evaluate_operand("0xk03", memory, 5U));
  TEST("test_evaluate_operand(\"0xk04\", memory, 4U)", () => test_evaluate_operand("0xk04", memory, 4U));
  TEST("test_evaluate_operand(\"b0xh3\", memory, 111U)", () => test_evaluate_operand("b0xh3", memory, 111U));
  ram[3] = (byte)(0x56);
  ram[4] = (byte)(0x78);
  TEST("test_evaluate_operand(\"b0xh0\", memory, 00U)", () => test_evaluate_operand("b0xh0", memory, 00U));
  TEST("test_evaluate_operand(\"b0xh1\", memory, 12U)", () => test_evaluate_operand("b0xh1", memory, 12U));
  TEST("test_evaluate_operand(\"b0x 1\", memory, 3412U)", () => test_evaluate_operand("b0x 1", memory, 3412U));
  TEST("test_evaluate_operand(\"b0xw1\", memory, 563412U)", () => test_evaluate_operand("b0xw1", memory, 563412U));
  TEST("test_evaluate_operand(\"b0xx1\", memory, 78563412U)", () => test_evaluate_operand("b0xx1", memory, 78563412U));
  TEST("test_evaluate_operand(\"b0xi1\", memory, 1234U)", () => test_evaluate_operand("b0xi1", memory, 1234U));
  TEST("test_evaluate_operand(\"b0xj1\", memory, 123456U)", () => test_evaluate_operand("b0xj1", memory, 123456U));
  TEST("test_evaluate_operand(\"b0xg1\", memory, 12345678U)", () => test_evaluate_operand("b0xg1", memory, 12345678U));
    }

    public static void test_evaluate_delta_memory_reference()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_operand_t op = default;
  string memaddr = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[256];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  memaddr = "d0xh1";

  parse = new rc_parse_state_t(memrefs);
  rc_parse_operand(ref op, ref memaddr, parse);

  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x00);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12);


  ram[1] = (byte)(0x13);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12U);

  ram[1] = (byte)(0x14);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x13U);

  ram[1] = (byte)(0x15);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x14U);

  ram[1] = (byte)(0x16);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x15U);

  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x16U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x16U);
    }

    public static void test_evaluate_prior_memory_reference()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_operand_t op = default;
  string memaddr = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[256];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  memaddr = "p0xh1";

  parse = new rc_parse_state_t(memrefs);
  rc_parse_operand(ref op, ref memaddr, parse);

  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x00);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x00);

  ram[1] = (byte)(0x13);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x12U);

  ram[1] = (byte)(0x14);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x13U);

  ram[1] = (byte)(0x15);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x14U);

  ram[1] = (byte)(0x16);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x15U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x15U);
  ASSERT_UNUM_EQUALS(evaluate_operand(ref op, memory, memrefs), 0x15U);
    }

    public static void test_evaluate_memory_references_float()
    {
  byte[] ram = {0x00, 0x00, 0x80, 0x3F, 0x81, 0x00, 0x00, 0x00, 0x00, 0x81};
  memory_t memory = new memory_t();
  memory.ram = ram;
  memory.size = (int)(ram.Length);

  TEST("test_evaluate_operand_float(\"fF0\", memory, 1.0)", () => test_evaluate_operand_float("fF0", memory, 1.0));
  TEST("test_evaluate_operand_float(\"fM4\", memory, 1.0)", () => test_evaluate_operand_float("fM4", memory, 1.0));
  TEST("test_evaluate_operand_float(\"fL6\", memory, 1.0)", () => test_evaluate_operand_float("fL6", memory, 1.0));
  TEST("test_evaluate_operand_float(\"bfF0\", memory, 1.0)", () => test_evaluate_operand_float("bfF0", memory, 1.0));
  TEST("test_evaluate_operand_float(\"bfM4\", memory, 1.0)", () => test_evaluate_operand_float("bfM4", memory, 1.0));
  TEST("test_evaluate_operand_float(\"bfL6\", memory, 1.0)", () => test_evaluate_operand_float("bfL6", memory, 1.0));
  TEST("test_evaluate_operand_float(\"~fF0\", memory, 1.0)", () => test_evaluate_operand_float("~fF0", memory, 1.0));
  TEST("test_evaluate_operand_float(\"~fM4\", memory, 1.0)", () => test_evaluate_operand_float("~fM4", memory, 1.0));
  TEST("test_evaluate_operand_float(\"~fL6\", memory, 1.0)", () => test_evaluate_operand_float("~fL6", memory, 1.0));
  ram[2] = (byte)(0x00); ram[3] = (byte)(0x40);
  ram[4] = (byte)(0x83); ram[5] = (byte)(0x40);
  ram[9] = (byte)(0x83); ram[8] = (byte)(0x00);

  TEST("test_evaluate_operand_float(\"fF0\", memory, 2.0)", () => test_evaluate_operand_float("fF0", memory, 2.0));
  TEST("test_evaluate_operand_float(\"fM4\", memory, 6.0)", () => test_evaluate_operand_float("fM4", memory, 6.0));
  TEST("test_evaluate_operand_float(\"fL6\", memory, 4.0)", () => test_evaluate_operand_float("fL6", memory, 4.0));
  TEST("test_evaluate_operand_float(\"bfF0\", memory, 2.0)", () => test_evaluate_operand_float("bfF0", memory, 2.0));
  TEST("test_evaluate_operand_float(\"bfM4\", memory, 6.0)", () => test_evaluate_operand_float("bfM4", memory, 6.0));
  TEST("test_evaluate_operand_float(\"bfL6\", memory, 4.0)", () => test_evaluate_operand_float("bfL6", memory, 4.0));
  TEST("test_evaluate_operand_float(\"~fF0\", memory, 2.0)", () => test_evaluate_operand_float("~fF0", memory, 2.0));
  TEST("test_evaluate_operand_float(\"~fM4\", memory, 6.0)", () => test_evaluate_operand_float("~fM4", memory, 6.0));
  TEST("test_evaluate_operand_float(\"~fL6\", memory, 4.0)", () => test_evaluate_operand_float("~fL6", memory, 4.0));
    }

    public static void test_evaluate_delta_memory_reference_float()
    {
  byte[] ram = {0x00, 0x00, 0x80, 0x3F};
  memory_t memory = new memory_t();
  rc_operand_t op = default;
  string memaddr = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[256];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  memaddr = "dff0";

  parse = new rc_parse_state_t(memrefs);
  rc_parse_operand(ref op, ref memaddr, parse);

  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 0.0);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 1.0);


  ram[3] = (byte)(0x40);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 1.0);

  ram[3] = (byte)(0x41);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 4.0);

  ram[3] = (byte)(0x42);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 16.0);

  ram[3] = (byte)(0x43);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 64.0);

  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 256.0);
  ASSERT_NUM_EQUALS(evaluate_operand_float(ref op, memory, memrefs), 256.0);
    }

    public static void test_operands_are_equal_const()
    {
  rc_operand_t one = default;
  rc_operand_t two = default;
  rc_operand_t one_b = default;
  rc_operand_t two_b = default;
  rc_operand_t one_float = default;

  rc_operand_set_const(ref one, 1);
  rc_operand_set_const(ref two, 2);
  rc_operand_set_const(ref one_b, 1);
  rc_operand_set_const(ref two_b, 2);
  rc_operand_set_float_const(ref one_float, 1.0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_float), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_float), 0);
    }

    public static void test_operands_are_equal_float_const()
    {
  rc_operand_t one = default;
  rc_operand_t two = default;
  rc_operand_t one_b = default;
  rc_operand_t two_b = default;
  rc_operand_t one_neg = default;
  rc_operand_t one_num = default;

  rc_operand_set_float_const(ref one, 1.0);
  rc_operand_set_float_const(ref two, 2.16);
  rc_operand_set_float_const(ref one_b, 1.0);
  rc_operand_set_float_const(ref two_b, 2.16);
  rc_operand_set_float_const(ref one_neg, -1.0);
  rc_operand_set_const(ref one_num, 1);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_neg), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_num), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_neg), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_num), 0);
    }

    public static void test_operands_are_equal_memref()
    {
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_parse_state_t parse = null;
  rc_operand_t one = default;
  rc_operand_t two = default;
  rc_operand_t one_b = default;
  rc_operand_t two_b = default;
  rc_operand_t one_large = default;
  rc_operand_t one_const = default;
  string memaddr = null;

  parse = new rc_parse_state_t(memrefs);

  memaddr = "0xH0001";
  rc_parse_operand(ref one, ref memaddr, parse);
  memaddr = "0xH0002";
  rc_parse_operand(ref two, ref memaddr, parse);
  memaddr = "0xH0001";
  rc_parse_operand(ref one_b, ref memaddr, parse);
  memaddr = "0xH0002";
  rc_parse_operand(ref two_b, ref memaddr, parse);
  memaddr = "0xX0001";
  rc_parse_operand(ref one_large, ref memaddr, parse);
  rc_operand_set_const(ref one_const, 1);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref two_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_large), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one, ref one_const), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref two_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_large), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref two, ref one_const), 0);
    }

    public static void test_operands_are_equal_recall()
    {
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_parse_state_t parse = null;
  rc_operand_t one_const = default;
  rc_operand_t two_const = default;
  rc_operand_t one_const_b = default;
  rc_operand_t one_float = default;
  rc_operand_t one_memref = default;
  rc_operand_t two_memref = default;
  rc_operand_t none = default;
  rc_operand_t none_b = default;
  string memaddr = null;

  parse = new rc_parse_state_t(memrefs);

  memaddr = "{recall}";
  rc_parse_operand(ref none, ref memaddr, parse);

  memaddr = "{recall}";
  rc_parse_operand(ref none_b, ref memaddr, parse);

  memaddr = "1";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref one_const, ref memaddr, parse);

  memaddr = "2";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref two_const, ref memaddr, parse);

  memaddr = "1";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref one_const_b, ref memaddr, parse);

  memaddr = "f1.0";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref one_float, ref memaddr, parse);

  memaddr = "0xH0001";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref one_memref, ref memaddr, parse);

  memaddr = "0xH0002";
  rc_parse_operand(ref parse.remember, ref memaddr, parse);
  memaddr = "{recall}";
  rc_parse_operand(ref two_memref, ref memaddr, parse);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref one_const), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref one_const_b), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref two_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref one_float), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref one_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref two_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_const, ref none), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref one_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref one_const_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref two_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref one_float), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref one_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref two_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_float, ref none), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref one_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref one_const_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref two_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref one_float), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref one_memref), 1);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref two_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref one_memref, ref none), 0);

  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref one_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref one_const_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref two_const), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref one_float), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref one_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref two_memref), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref none_b), 0);
  ASSERT_NUM_EQUALS(rc_operands_are_equal(ref none, ref none), 1);
    }

    public static void test_operand()
    {
  

  test_parse_memory_references();
  test_parse_delta_memory_references();
  test_parse_prior_memory_references();
  test_parse_bcd_memory_references();
  test_parse_inverted_memory_references();

  test_parse_unsigned_values();
  test_parse_signed_values();
  test_parse_hex_values();
  test_parse_float_values();

  test_evaluate_memory_references();
  TEST("test_evaluate_delta_memory_reference", () => test_evaluate_delta_memory_reference());
  TEST("test_evaluate_prior_memory_reference", () => test_evaluate_prior_memory_reference());

  test_evaluate_memory_references_float();
  TEST("test_evaluate_delta_memory_reference_float", () => test_evaluate_delta_memory_reference_float());

  TEST("test_operands_are_equal_const", () => test_operands_are_equal_const());
  TEST("test_operands_are_equal_float_const", () => test_operands_are_equal_float_const());
  TEST("test_operands_are_equal_memref", () => test_operands_are_equal_memref());
  TEST("test_operands_are_equal_recall", () => test_operands_are_equal_recall());
    }

}
