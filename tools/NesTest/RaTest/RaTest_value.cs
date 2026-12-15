// Translated from rcheevos test_rc_value.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_value
{
    static void test_evaluate_value(string memaddr, int expected_value)
    {
  rc_value_t self = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();

  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56, 0xDB, 0x0F, 0x49, 0x40};
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);


  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);

  eval_state = rc_init_eval_state(read_memory, memory);
  ret = rc_evaluate_value(self, eval_state);
  ASSERT_NUM_EQUALS(ret, expected_value);
    }

    static void test_invalid_value(string memaddr, int expected_error)
    {
  int ret = rc_value_size(memaddr);
  ASSERT_NUM_EQUALS(ret, expected_error);
    }

    static void test_measured_value_target(string memaddr, int expected_target)
    {
  rc_value_t self = null;
  char[] buffer = new char[2048];
  int ret = default;

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);


  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);

  ASSERT_NUM_EQUALS(self.conditions.conditions.required_hits, expected_target);
    }

    public static void test_evaluate_measured_value_with_pause()
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  rc_value_t self = null;
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];
  string memaddr = "P:0xH0003=hAB_M:0xH0002!=d0xH0002";
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);

  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);


  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[3] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[3] = (byte)(0xAB);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[3] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 2);
    }

    public static void test_evaluated_and_next_measured_if_value()
    {
  rc_value_t self = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  rc_condition_t cond2 = null;
  rc_condition_t cond4 = null;
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];
  string memaddr = "R:0xH0004=1_N:0xH0000=1.1._N:d0xH0000=9_Q:0xH0000=0.1._M:100";
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);

  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);

  cond2 = self.conditions.conditions.next;
  cond4 = cond2.next.next;


  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 0);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 1);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);


  ram[4] = (byte)(1);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 0);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);


  ram[4] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 1);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);


  ram[0] = (byte)(9);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 1);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 100);
  ASSERT_NUM_EQUALS(cond2.current_hits, 1);
  ASSERT_NUM_EQUALS(cond4.current_hits, 1);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 100);
  ASSERT_NUM_EQUALS(cond2.current_hits, 1);
  ASSERT_NUM_EQUALS(cond4.current_hits, 1);


  ram[4] = (byte)(1);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);
  ASSERT_NUM_EQUALS(cond2.current_hits, 0);
  ASSERT_NUM_EQUALS(cond4.current_hits, 0);
    }

    public static void test_evaluate_measured_value_with_reset()
    {
  rc_value_t self = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];
  string memaddr = "R:0xH0003=hAB_M:0xH0002!=d0xH0002";
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);

  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);


  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[3] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[3] = (byte)(0xAB);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[3] = (byte)(0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);
    }

    static void init_typed_value(ref rc_typed_value_t value, byte type, uint u32, double f32)
    {
  value.type = type;

  switch (type) {
    case RC_VALUE_TYPE_UNSIGNED:
      value.value.u32 = u32;
      break;

    case RC_VALUE_TYPE_SIGNED:
      value.value.i32 = unchecked((int)u32);
      break;

    case RC_VALUE_TYPE_FLOAT:
      value.value.f32 = (float)f32;
      break;

    case RC_VALUE_TYPE_NONE:
      value.value.u32 = 0xCDCDCDCD;
      break;

    default:
      break;
  }
    }

    static void _assert_typed_value(ref rc_typed_value_t value, byte type, uint u32, double f32)
    {
  ASSERT_NUM_EQUALS(value.type, type);

  switch (type) {
    case RC_VALUE_TYPE_UNSIGNED:
      ASSERT_NUM_EQUALS(value.value.u32, u32);
      break;

    case RC_VALUE_TYPE_SIGNED:
      ASSERT_NUM_EQUALS(value.value.i32, unchecked((int)u32));
      break;

    case RC_VALUE_TYPE_FLOAT:
      ASSERT_FLOAT_EQUALS(value.value.f32, (float)f32);
      break;

    default:
      break;
  }
    }

    static void test_typed_value_convert(byte type, uint u32, double f32, byte new_type, uint new_u32, double new_f32)
    {
  rc_typed_value_t value = default;
  init_typed_value(ref value, type, u32, f32);

  rc_typed_value_convert(ref value, new_type);

  _assert_typed_value(ref value, new_type, new_u32, new_f32);
    }

    public static void test_typed_value_conversion()
    {

  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_FLOAT, 0, 4294967295.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_FLOAT, 0, 4294967295.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 12, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_FLOAT, 0, -1.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_FLOAT, 0, -1.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, 12, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_UNSIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFF, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_SIGNED, 12, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_SIGNED, 12, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-1), 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_FLOAT, 0, 12.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_FLOAT, 0, 12.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_FLOAT, 0, -1.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_FLOAT, 0, -1.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 12.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 3.14159)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 3.14159));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 3, 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 3, 0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, 3, 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, 3, 0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_FLOAT, 0, -3.14159)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_FLOAT, 0, -3.14159));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFD, 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFD, 0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-3), 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-3), 0));
  TEST("test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_NONE, 0, 0)", () => test_typed_value_convert(RC_VALUE_TYPE_FLOAT, 0, -3.14159, RC_VALUE_TYPE_NONE, 0, 0));
    }

    static void test_typed_value_add(byte type, uint u32, double f32, byte amount_type, uint amount_u32, double amount_f32, uint result_u32, double result_f32)
    {
  rc_typed_value_t value = default;
  rc_typed_value_t amount = default;

  init_typed_value(ref value, type, u32, f32);
  init_typed_value(ref amount, amount_type, amount_u32, amount_f32);

  rc_typed_value_add(ref value, ref amount);

  if (result_f32 != 0.0) {
    _assert_typed_value(ref value, RC_VALUE_TYPE_FLOAT, result_u32, result_f32);
  }
  else if (type == RC_VALUE_TYPE_NONE) {
    _assert_typed_value(ref value, amount_type, result_u32, result_f32);
  }
  else {
    _assert_typed_value(ref value, type, result_u32, result_f32);
  }
    }

    public static void test_typed_value_addition()
    {

  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 8, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 8, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, 0, 8.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, 0, 8.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 0xFFFFFFFE, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 0xFFFFFFFE, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, unchecked((uint)-2), 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, unchecked((uint)-2), 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, 0, -2.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, 0, -2.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 14, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 14, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, 0, 14.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, 0, 14.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 4, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 4, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 4, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 4, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, 0, 4.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, 0, 4.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, 6, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, 6, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, unchecked((uint)-4), 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, unchecked((uint)-4), 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, -4.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, -4.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 2, 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, 2, 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, unchecked((uint)-8), 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, unchecked((uint)-8), 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, -4.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, -4.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, unchecked((uint)-6), 0.0)", () => test_typed_value_add(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, unchecked((uint)-6), 0.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, 0, 8.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, 0, 8.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, 8.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, 8.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 0, 4294967300.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, 0, 4294967300.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 0, 4.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 0, 4.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, 0, -2.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, 0, -2.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 6.0)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 6.0));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, 0, 5.14159)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, 0, 5.14159));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 0, 1.14159)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, 0, 1.14159));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, 5.14159)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, 0, 5.14159));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, 0, 9.16459)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, 0, 9.16459));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, 0, -4.85841)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, 0, -4.85841));
  TEST("test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 3.14159)", () => test_typed_value_add(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0.0, 0, 3.14159));
    }

    static void test_typed_value_multiply(byte type, uint u32, double f32, byte amount_type, uint amount_u32, double amount_f32, byte result_type, uint result_u32, double result_f32)
    {
  rc_typed_value_t value = default;
  rc_typed_value_t amount = default;

  init_typed_value(ref value, type, u32, f32);
  init_typed_value(ref amount, amount_type, amount_u32, amount_f32);

  rc_typed_value_multiply(ref value, ref amount);

  _assert_typed_value(ref value, result_type, result_u32, result_f32);
    }

    public static void test_typed_value_multiplication()
    {

  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, RC_VALUE_TYPE_UNSIGNED, 48, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 8, 0.0, RC_VALUE_TYPE_UNSIGNED, 48, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, RC_VALUE_TYPE_FLOAT, 0, 48.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 8.0, RC_VALUE_TYPE_FLOAT, 0, 48.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFF4, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFF4, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFF4, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFF4, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-12), 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-12), 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_SIGNED, 12, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 25769803764.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 25769803764.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -12.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -12.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -48.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -48.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 6.28318)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 6.28318));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -6.28318)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -6.28318));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 6.28318)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 6.28318));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 18.92179657)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 18.92179657));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -25.13272)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -25.13272));
  TEST("test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_multiply(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
    }

    static void test_typed_value_divide(byte type, uint u32, double f32, byte amount_type, uint amount_u32, double amount_f32, byte result_type, uint result_u32, double result_f32)
    {
  rc_typed_value_t value = default;
  rc_typed_value_t amount = default;

  init_typed_value(ref value, type, u32, f32);
  init_typed_value(ref amount, amount_type, amount_u32, amount_f32);

  rc_typed_value_divide(ref value, ref amount);

  _assert_typed_value(ref value, result_type, result_u32, result_f32);
    }

    public static void test_typed_value_division()
    {

  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_UNSIGNED, 3, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_UNSIGNED, 3, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.5, RC_VALUE_TYPE_FLOAT, 0, 2.4)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.5, RC_VALUE_TYPE_FLOAT, 0, 2.4));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, -3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, -3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-3), 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-3), 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, -3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_SIGNED, 3, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_SIGNED, 3, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_SIGNED, 3, 0.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_SIGNED, 3, 0.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.00000000139698386)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.00000000139698386));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -3.0)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -3.0));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -0.75)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -0.75));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 1.570795)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 1.570795));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -1.570795)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, -1.570795));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 1.570795)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 1.570795));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 0.52159887099)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 0.52159887099));
  TEST("test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -0.39269875)", () => test_typed_value_divide(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -8.0, RC_VALUE_TYPE_FLOAT, 0, -0.39269875));
    }

    static void test_typed_value_mod(byte type, uint u32, double f32, byte amount_type, uint amount_u32, double amount_f32, byte result_type, uint result_u32, double result_f32)
    {
  rc_typed_value_t value = default;
  rc_typed_value_t amount = default;

  init_typed_value(ref value, type, u32, f32);
  init_typed_value(ref amount, amount_type, amount_u32, amount_f32);

  rc_typed_value_modulus(ref value, ref amount);

  _assert_typed_value(ref value, result_type, result_u32, result_f32);
    }

    public static void test_typed_value_modulus()
    {

  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_NONE, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_UNSIGNED, 2, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.25, RC_VALUE_TYPE_FLOAT, 0, 1.5)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.25, RC_VALUE_TYPE_FLOAT, 0, 1.5));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFC, 0.0, RC_VALUE_TYPE_UNSIGNED, 6, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFC, 0.0, RC_VALUE_TYPE_UNSIGNED, 6, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_UNSIGNED, 6, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_UNSIGNED, 6, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_UNSIGNED, 6, 0.0, RC_VALUE_TYPE_FLOAT, 0, -4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, -2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, -2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFC, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFC, 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, -4.0, RC_VALUE_TYPE_FLOAT, 0, -2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_SIGNED, unchecked((uint)-6), 0.0, RC_VALUE_TYPE_FLOAT, 0, -4.0, RC_VALUE_TYPE_FLOAT, 0, -2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 4, 0.0, RC_VALUE_TYPE_FLOAT, 0, 2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, 4.0, RC_VALUE_TYPE_FLOAT, 0, 2.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 6.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_UNSIGNED, 0xFFFFFFFE, 0.0, RC_VALUE_TYPE_FLOAT, 0, 6.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_SIGNED, unchecked((uint)-2), 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -5.0, RC_VALUE_TYPE_FLOAT, 0, 1.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 6.0, RC_VALUE_TYPE_FLOAT, 0, -5.0, RC_VALUE_TYPE_FLOAT, 0, 1.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_UNSIGNED, 2, 0.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_FLOAT, 0, 3.141590)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_SIGNED, unchecked((uint)-4), 0.0, RC_VALUE_TYPE_FLOAT, 0, 3.141590));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 2.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 1.570795, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 1.570795, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 3.141590)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, 6.023, RC_VALUE_TYPE_FLOAT, 0, 3.141590));
  TEST("test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590)", () => test_typed_value_mod(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -2.0, RC_VALUE_TYPE_FLOAT, 0, 1.141590));
    }

    static void test_typed_value_negate(byte type, int i32, double f32, byte expected_type, int result_i32, double result_f32)
    {
  rc_typed_value_t value = default;

  init_typed_value(ref value, type, (uint)i32, f32);

  rc_typed_value_negate(ref value);

  _assert_typed_value(ref value, expected_type, (uint)result_i32, result_f32);
    }

    public static void test_typed_value_negation()
    {

  TEST("test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, 99, 0.0, RC_VALUE_TYPE_SIGNED, -99, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, 99, 0.0, RC_VALUE_TYPE_SIGNED, -99, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, unchecked((int)0xFFFFFFFF), 0.0, RC_VALUE_TYPE_SIGNED, 1, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_UNSIGNED, unchecked((int)0xFFFFFFFF), 0.0, RC_VALUE_TYPE_SIGNED, 1, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_SIGNED, 0, 0.0, RC_VALUE_TYPE_SIGNED, 0, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_SIGNED, 99, 0.0, RC_VALUE_TYPE_SIGNED, -99, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_SIGNED, 99, 0.0, RC_VALUE_TYPE_SIGNED, -99, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_SIGNED, -1, 0.0, RC_VALUE_TYPE_SIGNED, 1, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_SIGNED, -1, 0.0, RC_VALUE_TYPE_SIGNED, 1, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 0.0, RC_VALUE_TYPE_FLOAT, 0, 0.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 99.0, RC_VALUE_TYPE_FLOAT, 0, -99.0)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 99.0, RC_VALUE_TYPE_FLOAT, 0, -99.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_FLOAT, 0, 1.0)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, -1.0, RC_VALUE_TYPE_FLOAT, 0, 1.0));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 0.1, RC_VALUE_TYPE_FLOAT, 0, -0.1)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 0.1, RC_VALUE_TYPE_FLOAT, 0, -0.1));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -3.14159)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, 3.14159, RC_VALUE_TYPE_FLOAT, 0, -3.14159));
  TEST("test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, -2.7, RC_VALUE_TYPE_FLOAT, 0, 2.7)", () => test_typed_value_negate(RC_VALUE_TYPE_FLOAT, 0, -2.7, RC_VALUE_TYPE_FLOAT, 0, 2.7));
    }

    public static void test_addhits_float_coercion()
    {
  rc_value_t self = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  byte[] ram = { 0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0xC0, 0x3F };
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];

  string memaddr = "A:0_A:fF0004*10_B:dfF0004*10_C:0=1_M:0=1";
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);

  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);







  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[7] = (byte)(0x3f); ram[6] = (byte)(0xe0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[6] = (byte)(0xe8); ram[5] = (byte)(0xf5); ram[4] = (byte)(0xc3);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[7] = (byte)(0x40); ram[6] = (byte)(0x03); ram[5] = (byte)(0xd7); ram[4] = (byte)(0x0a);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);
    }

    public static void test_addhits_float_coercion_remembered()
    {
  rc_value_t self = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  byte[] ram = { 0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0xC0, 0x3F };
  memory_t memory = new memory_t();
  char[] buffer = new char[2048];

  string memaddr = "A:0_B:dfF0004*10_K:0_A:0_A:fF0004*10_C:{recall}=1_M:0=1";
  int ret = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  ret = rc_value_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(ret, 0);

  self = rc_parse_value(memaddr);
  ASSERT_PTR_NOT_NULL(self);





  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[7] = (byte)(0x3f); ram[6] = (byte)(0xe0);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 0);


  ram[6] = (byte)(0xe8); ram[5] = (byte)(0xf5); ram[4] = (byte)(0xc3);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);


  ram[7] = (byte)(0x40); ram[6] = (byte)(0x03); ram[5] = (byte)(0xd7); ram[4] = (byte)(0x0a);
  ASSERT_NUM_EQUALS(rc_evaluate_value(self, eval_state), 1);
    }

    public static void test_value()
    {
  




  TEST("test_evaluate_value(\"V6\", 6)", () => test_evaluate_value("V6", 6));
  TEST("test_evaluate_value(\"V6*2\", 12)", () => test_evaluate_value("V6*2", 12));
  TEST("test_evaluate_value(\"V6*0.5\", 3)", () => test_evaluate_value("V6*0.5", 3));
  TEST("test_evaluate_value(\"V-6\", -6)", () => test_evaluate_value("V-6", -6));
  TEST("test_evaluate_value(\"V-6*2\", -12)", () => test_evaluate_value("V-6*2", -12));
  TEST("test_evaluate_value(\"0xH0001_0xH0002\", 0x12 + 0x34)", () => test_evaluate_value("0xH0001_0xH0002", 0x12 + 0x34));
  TEST("test_evaluate_value(\"0xH0001*100_0xH0002*0.5_0xL0003\", 0x12 * 100 + 0x34 / 2 + 0x0B)", () => test_evaluate_value("0xH0001*100_0xH0002*0.5_0xL0003", 0x12 * 100 + 0x34 / 2 + 0x0B));
  TEST("test_evaluate_value(\"0xH0001$0xH0002\", 0x34)", () => test_evaluate_value("0xH0001$0xH0002", 0x34));
  TEST("test_evaluate_value(\"0xH0001_0xH0004*3$0xH0002*0xL0003\", 0x34 * 0x0B)", () => test_evaluate_value("0xH0001_0xH0004*3$0xH0002*0xL0003", 0x34 * 0x0B));
  TEST("test_evaluate_value(\"0xH0001_V-20\", 0x12 - 20)", () => test_evaluate_value("0xH0001_V-20", 0x12 - 20));
  TEST("test_evaluate_value(\"0xH0001_H10\", 0x12 + 0x10)", () => test_evaluate_value("0xH0001_H10", 0x12 + 0x10));
  TEST("test_evaluate_value(\"100-0xH0002\", 100 - 0x34)", () => test_evaluate_value("100-0xH0002", 100 - 0x34));
  TEST("test_evaluate_value(\"0xh0000*-1_99_0xh0001*-100_5900\", 4199)", () => test_evaluate_value("0xh0000*-1_99_0xh0001*-100_5900", 4199));
  TEST("test_evaluate_value(\"v5900_0xh0000*-1.0_0xh0001*-100.0\", 4100)", () => test_evaluate_value("v5900_0xh0000*-1.0_0xh0001*-100.0", 4100));
  TEST("test_evaluate_value(\"v5900_0xh0000*v-1_0xh0001*v-100\", 4100)", () => test_evaluate_value("v5900_0xh0000*v-1_0xh0001*v-100", 4100));
  TEST("test_evaluate_value(\"0xH01*4\", 0x12 * 4)", () => test_evaluate_value("0xH01*4", 0x12 * 4));
  TEST("test_evaluate_value(\"0xH01*0.5\", 0x12 / 2)", () => test_evaluate_value("0xH01*0.5", 0x12 / 2));
  TEST("test_evaluate_value(\"0xH01/2\", 0x12 / 2)", () => test_evaluate_value("0xH01/2", 0x12 / 2));
  TEST("test_evaluate_value(\"0xH01*0xH02\", 0x12 * 0x34)", () => test_evaluate_value("0xH01*0xH02", 0x12 * 0x34));
  TEST("test_evaluate_value(\"0xH01*0xT02\", 0)", () => test_evaluate_value("0xH01*0xT02", 0));
  TEST("test_evaluate_value(\"0xH01*~0xT02\", 0x12)", () => test_evaluate_value("0xH01*~0xT02", 0x12));
  TEST("test_evaluate_value(\"0xH01*~0xH02\", 0x12 * (0x34 ^ 0xff))", () => test_evaluate_value("0xH01*~0xH02", 0x12 * (0x34 ^ 0xff)));
  TEST("test_evaluate_value(\"0xH0002=0\", 0x34)", () => test_evaluate_value("0xH0002=0", 0x34));
  TEST("test_evaluate_value(\"0xH0000=1_0xH0001=99_0xH0002>200\", 0x00 + 0x12 + 0x34)", () => test_evaluate_value("0xH0000=1_0xH0001=99_0xH0002>200", 0x00 + 0x12 + 0x34));
  TEST("test_evaluate_value(\"B0xH01\", 12)", () => test_evaluate_value("B0xH01", 12));
  TEST("test_evaluate_value(\"B0x00001\", 3412)", () => test_evaluate_value("B0x00001", 3412));
  TEST("test_evaluate_value(\"B0xH03\", 111)", () => test_evaluate_value("B0xH03", 111));
  TEST("test_evaluate_value(\"B0xW00\", 341200)", () => test_evaluate_value("B0xW00", 341200));
  TEST("test_evaluate_value(\"A:f-1.0_M:0\", unchecked((int)0xFFFFFFFF))", () => test_evaluate_value("A:f-1.0_M:0", unchecked((int)0xFFFFFFFF)));
  TEST("test_evaluate_value(\"A:f4294967000.0_M:0\", unchecked((int)0xFFFFFF00))", () => test_evaluate_value("A:f4294967000.0_M:0", unchecked((int)0xFFFFFF00)));
  TEST("test_evaluate_value(\"A:f-2147483000.0_M:0\", unchecked((int)0x80000280))", () => test_evaluate_value("A:f-2147483000.0_M:0", unchecked((int)0x80000280)));
  TEST("test_measured_value_target(\"M:0xH0002\", 0)", () => test_measured_value_target("M:0xH0002", 0));
  TEST("test_measured_value_target(\"M:0xH0002!=d0xH0002\", unchecked((uint)-1))", () => test_measured_value_target("M:0xH0002!=d0xH0002", -1));
  TEST("test_measured_value_target(\"M:0xH0002!=d0xH0002.99.\", unchecked((uint)-1))", () => test_measured_value_target("M:0xH0002!=d0xH0002.99.", -1));
  TEST("test_measured_value_target(\"M:0xH0002<100\", unchecked((uint)-1))", () => test_measured_value_target("M:0xH0002<100", -1));
  TEST("test_evaluate_value(\"M:0xH0002\", 0x34)", () => test_evaluate_value("M:0xH0002", 0x34));
  TEST("test_evaluate_value(\"A:0xH0001_M:0xH0002\", 0x12 + 0x34)", () => test_evaluate_value("A:0xH0001_M:0xH0002", 0x12 + 0x34));
  TEST("test_evaluate_value(\"B:0xH0001_M:0xH0002\", 0x34 - 0x12)", () => test_evaluate_value("B:0xH0001_M:0xH0002", 0x34 - 0x12));
  TEST("test_evaluate_value(\"C:0xH0000=0_M:0xH0002=52\", 2)", () => test_evaluate_value("C:0xH0000=0_M:0xH0002=52", 2));
  TEST("test_evaluate_value(\"C:0xH0000=0_D:0xH0001=18_M:0xH0002=52\", 1)", () => test_evaluate_value("C:0xH0000=0_D:0xH0001=18_M:0xH0002=52", 1));
  TEST("test_evaluate_value(\"N:0xH0000=0_M:0xH0002=52\", 1)", () => test_evaluate_value("N:0xH0000=0_M:0xH0002=52", 1));
  TEST("test_evaluate_value(\"O:0xH0000=0_M:0xH0002=0\", 1)", () => test_evaluate_value("O:0xH0000=0_M:0xH0002=0", 1));
  TEST("test_evaluate_value(\"I:0xH0000_M:0xH0002\", 0x34)", () => test_evaluate_value("I:0xH0000_M:0xH0002", 0x34));
  TEST("test_evaluate_value(\"M:0xH0002*2\", 0x34 * 2)", () => test_evaluate_value("M:0xH0002*2", 0x34 * 2));
  TEST("test_evaluate_value(\"M:0xH0002/2\", 0x34 / 2)", () => test_evaluate_value("M:0xH0002/2", 0x34 / 2));
  TEST("test_evaluate_value(\"M:0xH0002%2\", 0x34 % 2)", () => test_evaluate_value("M:0xH0002%2", 0x34 % 2));
  TEST("test_evaluate_value(\"M:0xH0001%3\", 0x12 % 3)", () => test_evaluate_value("M:0xH0001%3", 0x12 % 3));
  TEST("test_evaluate_value(\"A:0xH0001*2_A:0xH0002*2_M:0\", 0x12 * 2 + 0x34 * 2)", () => test_evaluate_value("A:0xH0001*2_A:0xH0002*2_M:0", 0x12 * 2 + 0x34 * 2));
  TEST("test_evaluate_value(\"A:0xH0001%3_A:0xH0002%4_M:0\", 0x12 % 3 + 0x34 % 4)", () => test_evaluate_value("A:0xH0001%3_A:0xH0002%4_M:0", 0x12 % 3 + 0x34 % 4));
  TEST("test_evaluate_value(\"A:0xH0001*2_M:0xH0002*2\", 0x12 * 2 + 0x34 * 2)", () => test_evaluate_value("A:0xH0001*2_M:0xH0002*2", 0x12 * 2 + 0x34 * 2));
  TEST("test_evaluate_value(\"A:0xH0001/2_M:0xH0002/2\", 0x12 / 2 + 0x34 / 2)", () => test_evaluate_value("A:0xH0001/2_M:0xH0002/2", 0x12 / 2 + 0x34 / 2));
  TEST("test_evaluate_value(\"A:0xH0001%3_M:0xH0002%4\", 0x12 % 3 + 0x34 % 4)", () => test_evaluate_value("A:0xH0001%3_M:0xH0002%4", 0x12 % 3 + 0x34 % 4));
  TEST("test_evaluate_value(\"A:0xH0001&15_M:0xH0002&15\", (0x12 & 15) + (0x34 & 15))", () => test_evaluate_value("A:0xH0001&15_M:0xH0002&15", (0x12 & 15) + (0x34 & 15)));
  TEST("test_invalid_value(\"M:0xH0002=6SM:0xH0003=6\", RC_INVALID_VALUE_FLAG)", () => test_invalid_value("M:0xH0002=6SM:0xH0003=6", RC_INVALID_VALUE_FLAG));
  TEST("test_invalid_value(\"SM:0xH0002=6SM:0xH0003=6\", RC_INVALID_MEMORY_OPERAND)", () => test_invalid_value("SM:0xH0002=6SM:0xH0003=6", RC_INVALID_MEMORY_OPERAND));
  TEST("test_invalid_value(\"T:0xH0002=6\", RC_INVALID_VALUE_FLAG)", () => test_invalid_value("T:0xH0002=6", RC_INVALID_VALUE_FLAG));
  TEST("test_invalid_value(\"A:0xH0002_0xH0003>10.99.\", RC_INVALID_VALUE_FLAG)", () => test_invalid_value("A:0xH0002_0xH0003>10.99.", RC_INVALID_VALUE_FLAG));
  TEST("test_invalid_value(\"A:0xH0002_A:0xH0003\", RC_MISSING_VALUE_MEASURED)", () => test_invalid_value("A:0xH0002_A:0xH0003", RC_MISSING_VALUE_MEASURED));
  TEST("test_invalid_value(\"0000000000000000000000000000000000000000000000000000000000000*0.5\", RC_INVALID_VALUE)", () => test_invalid_value("0000000000000000000000000000000000000000000000000000000000000*0.5", RC_INVALID_VALUE));
  TEST("test_evaluate_value(\"M:fF0005\", 3)", () => test_evaluate_value("M:fF0005", 3));
  TEST("test_evaluate_value(\"A:fF0005*10_M:0\", 31)", () => test_evaluate_value("A:fF0005*10_M:0", 31));
  TEST("test_evaluate_value(\"A:fF0005*f11.2_M:f6.9\", 42)", () => test_evaluate_value("A:fF0005*f11.2_M:f6.9", 42));
  TEST("test_evaluate_value(\"A:fF0005*f5.555555555555555555555555555555555555555555555556_M:f6.9\", 24)", () => test_evaluate_value("A:fF0005*f5.555555555555555555555555555555555555555555555556_M:f6.9", 24));
  TEST("test_evaluate_value(\"M:0xH0002!=d0xH0002\", 1)", () => test_evaluate_value("M:0xH0002!=d0xH0002", 1));
  TEST("test_evaluate_value(\"A:0xH0001/2_M:0\", 9)", () => test_evaluate_value("A:0xH0001/2_M:0", 9));
  TEST("test_evaluate_value(\"A:0xH0001/5_M:0\", 3)", () => test_evaluate_value("A:0xH0001/5_M:0", 3));
  TEST("test_evaluate_value(\"M:0xH0001/5\", 3)", () => test_evaluate_value("M:0xH0001/5", 3));
  TEST("test_evaluate_value(\"A:0xH0002/0xH0001_M:0\", 2)", () => test_evaluate_value("A:0xH0002/0xH0001_M:0", 2));
  TEST("test_evaluate_value(\"A:0xH0001/0xH0002_M:0\", 0)", () => test_evaluate_value("A:0xH0001/0xH0002_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0001/0xH0001_M:0\", 1)", () => test_evaluate_value("A:0xH0001/0xH0001_M:0", 1));
  TEST("test_evaluate_value(\"A:0xH0001/0xH0000_M:0\", 0)", () => test_evaluate_value("A:0xH0001/0xH0000_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0000/0xH0000_M:0\", 0)", () => test_evaluate_value("A:0xH0000/0xH0000_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0000/0xH0001_M:0\", 0)", () => test_evaluate_value("A:0xH0000/0xH0001_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0001%3_M:0\", 0)", () => test_evaluate_value("A:0xH0001%3_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0001%5_M:0\", 3)", () => test_evaluate_value("A:0xH0001%5_M:0", 3));
  TEST("test_evaluate_value(\"A:0xH0001%7_M:0\", 4)", () => test_evaluate_value("A:0xH0001%7_M:0", 4));
  TEST("test_evaluate_value(\"A:0xH0002%0xH0001_M:0\", 16)", () => test_evaluate_value("A:0xH0002%0xH0001_M:0", 16));
  TEST("test_evaluate_value(\"A:0xH0001%0xH0002_M:0\", 18)", () => test_evaluate_value("A:0xH0001%0xH0002_M:0", 18));
  TEST("test_evaluate_value(\"A:0xH0001%0xH0001_M:0\", 0)", () => test_evaluate_value("A:0xH0001%0xH0001_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0001%0xH0000_M:0\", 0)", () => test_evaluate_value("A:0xH0001%0xH0000_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0000%0xH0000_M:0\", 0)", () => test_evaluate_value("A:0xH0000%0xH0000_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0000%0xH0001_M:0\", 0)", () => test_evaluate_value("A:0xH0000%0xH0001_M:0", 0));
  TEST("test_evaluate_value(\"A:0xH0000%0xH0001_M:0\", 0)", () => test_evaluate_value("A:0xH0000%0xH0001_M:0", 0));
  TEST("test_evaluate_value(\"A:f5.5%f2.0_M:0\", 1)", () => test_evaluate_value("A:f5.5%f2.0_M:0", 1));
  TEST("test_evaluate_value(\"A:f123.7%f5.65_M:0\", 5)", () => test_evaluate_value("A:f123.7%f5.65_M:0", 5));
  TEST("test_evaluate_value(\"A:0xH01%f7.5_A:0xH02%f5.5_M:0\", 5)", () => test_evaluate_value("A:0xH01%f7.5_A:0xH02%f5.5_M:0", 5));
  TEST("test_evaluate_value(\"A:0xH0001+3_M:0\", 21)", () => test_evaluate_value("A:0xH0001+3_M:0", 21));
  TEST("test_evaluate_value(\"A:0xH0002+0xH0001_M:0\", 70)", () => test_evaluate_value("A:0xH0002+0xH0001_M:0", 70));
  TEST("test_evaluate_value(\"A:fF5+f2_M:0\", 5)", () => test_evaluate_value("A:fF5+f2_M:0", 5));
  TEST("test_evaluate_value(\"A:f5.5+f2.0_M:0\", 7)", () => test_evaluate_value("A:f5.5+f2.0_M:0", 7));
  TEST("test_evaluate_value(\"A:f5.5+f2.7_M:0\", 8)", () => test_evaluate_value("A:f5.5+f2.7_M:0", 8));
  TEST("test_evaluate_value(\"B:0xH0001+3_M:100\", 79)", () => test_evaluate_value("B:0xH0001+3_M:100", 79));
  TEST("test_evaluate_value(\"I:0xH0000+3_M:0x0\", 0x56AB)", () => test_evaluate_value("I:0xH0000+3_M:0x0", 0x56AB));
  TEST("test_evaluate_value(\"A:0xH0001-3_M:0\", 15)", () => test_evaluate_value("A:0xH0001-3_M:0", 15));
  TEST("test_evaluate_value(\"A:0xH0002-0xH0001_M:0\", 34)", () => test_evaluate_value("A:0xH0002-0xH0001_M:0", 34));
  TEST("test_evaluate_value(\"A:fF5-f2_M:0\", 1)", () => test_evaluate_value("A:fF5-f2_M:0", 1));
  TEST("test_evaluate_value(\"A:f5.5-f2.0_M:0\", 3)", () => test_evaluate_value("A:f5.5-f2.0_M:0", 3));
  TEST("test_evaluate_value(\"A:f5.5-f2.7_M:0\", 2)", () => test_evaluate_value("A:f5.5-f2.7_M:0", 2));
  TEST("test_evaluate_value(\"A:f5.5-f7.2_M:0\", unchecked((int)0xFFFFFFFF))", () => test_evaluate_value("A:f5.5-f7.2_M:0", unchecked((int)0xFFFFFFFF)));
  TEST("test_evaluate_value(\"B:0xH0001-3_M:100\",85)", () => test_evaluate_value("B:0xH0001-3_M:100",85));
  TEST("test_evaluate_value(\"0xH03/2_0xH03/2\", 0xAA)", () => test_evaluate_value("0xH03/2_0xH03/2", 0xAA));
  TEST("test_evaluate_value(\"0xH03/f2.0_0xH03/f2.0\", 0xAB)", () => test_evaluate_value("0xH03/f2.0_0xH03/f2.0", 0xAB));
  TEST("test_evaluate_value(\"0xH03*0.5_0xH03*0.5\", 0xAB)", () => test_evaluate_value("0xH03*0.5_0xH03*0.5", 0xAB));
  TEST("test_evaluate_value(\"A:0xH03/2_A:0xH03/2_M:0\", 0xAA)", () => test_evaluate_value("A:0xH03/2_A:0xH03/2_M:0", 0xAA));
  TEST("test_evaluate_value(\"A:0xH03/f2.0_A:0xH03/f2.0_M:0\", 0xAB)", () => test_evaluate_value("A:0xH03/f2.0_A:0xH03/f2.0_M:0", 0xAB));
  TEST("test_evaluate_value(\"I:0xH0001-17_M:0x0\", 0x3412)", () => test_evaluate_value("I:0xH0001-17_M:0x0", 0x3412));
  TEST("test_evaluate_value(\"Q:0xH0001!=0_M:0xH0002\", 0x34)", () => test_evaluate_value("Q:0xH0001!=0_M:0xH0002", 0x34));
  TEST("test_evaluate_value(\"Q:0xH0001=0_M:0xH0002\", 0)", () => test_evaluate_value("Q:0xH0001=0_M:0xH0002", 0));
  TEST("test_evaluate_value(\"Q:0xH0001!=0_M:1\", 1)", () => test_evaluate_value("Q:0xH0001!=0_M:1", 1));
  TEST("test_evaluated_and_next_measured_if_value", () => test_evaluated_and_next_measured_if_value());


  TEST("test_evaluate_value(\"K:0xH01_M:{recall}\", 0x12)", () => test_evaluate_value("K:0xH01_M:{recall}", 0x12));
  TEST("test_evaluate_value(\"K:0xH01_K:{recall}*2_M:{recall}\", 0x24)", () => test_evaluate_value("K:0xH01_K:{recall}*2_M:{recall}", 0x24));
  TEST("test_evaluate_value(\"K:0xH01*0xH02_M:{recall}\", 0x3A8)", () => test_evaluate_value("K:0xH01*0xH02_M:{recall}", 0x3A8));
  TEST("test_evaluate_value(\"A:4_K:0xH01_K:{recall}*2_M:{recall}\", 44)", () => test_evaluate_value("A:4_K:0xH01_K:{recall}*2_M:{recall}", 44));
  TEST("test_evaluate_value(\"A:4_K:2*8_M:{recall}\", 20)", () => test_evaluate_value("A:4_K:2*8_M:{recall}", 20));
  TEST("test_evaluate_value(\"A:4_K:2*8_A:{recall}*2_M:4*{recall}\", 120)", () => test_evaluate_value("A:4_K:2*8_A:{recall}*2_M:4*{recall}", 120));
  TEST("test_evaluate_value(\"K:0xH01_A:{recall}*2_K:0xH02_M:{recall}*3\", 264)", () => test_evaluate_value("K:0xH01_A:{recall}*2_K:0xH02_M:{recall}*3", 264));
  TEST("test_evaluate_value(\"K:0xH01*2_Q:{recall}<40_P:{recall}=36_M:{recall}\", 36)", () => test_evaluate_value("K:0xH01*2_Q:{recall}<40_P:{recall}=36_M:{recall}", 36));
  TEST("test_evaluate_value(\"K:0xH01*2_P:{recall}=18_M:{recall}\", 36)", () => test_evaluate_value("K:0xH01*2_P:{recall}=18_M:{recall}", 36));
  TEST("test_evaluate_value(\"K:1_I:{recall}_M:0x02\", 0x56AB)", () => test_evaluate_value("K:1_I:{recall}_M:0x02", 0x56AB));
  TEST("test_evaluate_value(\"K:1_I:{recall}_K:0x02_M:{recall}\", 0x56AB)", () => test_evaluate_value("K:1_I:{recall}_K:0x02_M:{recall}", 0x56AB));
  TEST("test_evaluate_value(\"K:5_C:{recall}>3_C:{recall}<7_C:{recall}>5_M:0=1\", 2)", () => test_evaluate_value("K:5_C:{recall}>3_C:{recall}<7_C:{recall}>5_M:0=1", 2));
  TEST("test_evaluate_value(\"K:5_A:1_M:{recall}\", 6)", () => test_evaluate_value("K:5_A:1_M:{recall}", 6));
  TEST("test_evaluate_value(\"K:5_A:1_C:{recall}=6_B:1_C:{recall}=4_M:0=1\", 2)", () => test_evaluate_value("K:5_A:1_C:{recall}=6_B:1_C:{recall}=4_M:0=1", 2));
  TEST("test_evaluate_value(\"A:{recall}_M:1\", 1)", () => test_evaluate_value("A:{recall}_M:1", 1));
  TEST("test_evaluate_value(\"K:{recall}^255_M:{recall}\", 255)", () => test_evaluate_value("K:{recall}^255_M:{recall}", 255));
  TEST("test_evaluate_value(\"A:1_K:2_M:{recall}\", 3)", () => test_evaluate_value("A:1_K:2_M:{recall}", 3));
  TEST("test_evaluate_measured_value_with_pause", () => test_evaluate_measured_value_with_pause());
  TEST("test_evaluate_measured_value_with_reset", () => test_evaluate_measured_value_with_reset());


  TEST("test_evaluate_value(\"0xX0001*0xH0004\", 0x1D837E0C)", () => test_evaluate_value("0xX0001*0xH0004", 0x1D837E0C));
  test_typed_value_conversion();
  test_typed_value_addition();
  test_typed_value_multiplication();
  test_typed_value_division();
  test_typed_value_modulus();
  test_typed_value_negation();

  test_addhits_float_coercion();
  test_addhits_float_coercion_remembered();
    }

}
