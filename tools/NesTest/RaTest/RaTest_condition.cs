// Translated from rcheevos test_rc_condition.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_condition
{
    static void _assert_operand(ref rc_operand_t self, byte expected_type, byte expected_size, uint expected_address)
    {
  ASSERT_NUM_EQUALS(self.type, expected_type);

  switch (expected_type) {
    case RC_OPERAND_ADDRESS:
    case RC_OPERAND_DELTA:
    case RC_OPERAND_PRIOR:
      ASSERT_NUM_EQUALS(self.size, expected_size);
      ASSERT_NUM_EQUALS(self.value.memref.address, expected_address);
      break;

    case RC_OPERAND_CONST:
      ASSERT_NUM_EQUALS(self.value.num, expected_address);
      break;
  }
    }

    static void _assert_parse_condition(string memaddr, byte expected_type, byte expected_left_type, byte expected_left_size, uint expected_left_value, byte expected_operator, byte expected_right_type, byte expected_right_size, uint expected_right_value, uint expected_required_hits)
    {
    rc_condition_t self = null;
    rc_parse_state_t parse = null;
    rc_memrefs_t memrefs = new rc_memrefs_t();
    char[] buffer = new char[512];

    parse = new rc_parse_state_t(memrefs);
    self = rc_parse_condition(ref memaddr, parse);

    ASSERT_NUM_EQUALS(self.type, expected_type);
    _assert_operand(ref self.operand1, expected_left_type, expected_left_size, expected_left_value);
    ASSERT_NUM_EQUALS(self.oper, expected_operator);
    _assert_operand(ref self.operand2, expected_right_type, expected_right_size, expected_right_value);
    ASSERT_NUM_EQUALS(self.required_hits, expected_required_hits);
    }

    static void test_parse_condition(string memaddr, byte expected_type, byte expected_left_type, byte expected_operator, uint expected_required_hits)
    {
  if (expected_operator == RC_OPERATOR_NONE) {
    _assert_parse_condition(memaddr, expected_type, expected_left_type, RC_MEMSIZE_8_BITS, 0x1234U,                                            expected_operator, RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 0U, expected_required_hits);
  }
  else {
    _assert_parse_condition(memaddr, expected_type, expected_left_type, RC_MEMSIZE_8_BITS, 0x1234U,                                            expected_operator, RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 8U, expected_required_hits);
  }
    }

    static void test_parse_operands(string memaddr, byte expected_left_type, byte expected_left_size, uint expected_left_value, byte expected_right_type, byte expected_right_size, uint expected_right_value)
    {
  _assert_parse_condition(memaddr, RC_CONDITION_STANDARD, expected_left_type, expected_left_size, expected_left_value,                                            RC_OPERATOR_EQ, expected_right_type, expected_right_size, expected_right_value, 0);
    }

    static void test_parse_modifier(string memaddr, byte expected_operator, byte expected_operand, double expected_multiplier)
    {
  _assert_parse_condition(memaddr, RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U,                                            expected_operator, expected_operand, RC_MEMSIZE_8_BITS, unchecked((uint)(int)expected_multiplier), 0);
    }

    static void test_parse_modifier_shorthand(string memaddr, byte expected_type)
    {
  _assert_parse_condition(memaddr, expected_type, RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U,                                            RC_OPERATOR_NONE, RC_OPERAND_CONST, RC_MEMSIZE_8_BITS, 1U, 0);
    }

    static void test_parse_condition_error(string memaddr, int expected_error)
    {
  if (expected_error == RC_OK) {
    ASSERT_NUM_GREATER(rc_trigger_size(memaddr), 0);
  } else {
    ASSERT_NUM_EQUALS(rc_trigger_size(memaddr), expected_error);
  }
    }

    static int evaluate_condition(rc_condition_t cond, memory_t memory, rc_memrefs_t memrefs)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  eval_state = rc_init_eval_state(read_memory, memory);

  rc_update_memref_values(memrefs, eval_state);
  return rc_test_condition(cond, eval_state);
    }

    static void test_evaluate_condition(string memaddr, byte expected_comparator, int expected_result)
    {
  rc_condition_t self = null;
  rc_parse_state_t parse = null;
  rc_eval_state_t eval_state = new rc_eval_state_t();
  char[] buffer = new char[512];
  rc_memrefs_t memrefs = new rc_memrefs_t();
  int ret = default;
  byte[] ram = {0x00, 0x11, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  eval_state = rc_init_eval_state(read_memory, memory);

  parse = new rc_parse_state_t(memrefs);
  self = rc_parse_condition(ref memaddr, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(memaddr), 0);

  rc_update_memref_values(memrefs, eval_state);
  ram[1] = (byte)(0x12);

  ASSERT_NUM_EQUALS(self.optimized_comparator, expected_comparator);
  ret = evaluate_condition(self, memory, memrefs);

  if (expected_result != 0) {
    ASSERT_NUM_EQUALS(ret, 1);
  } else {
    ASSERT_NUM_EQUALS(ret, 0);
  }
    }

    static void test_default_comparator(string memaddr)
    {
  rc_condset_t condset = null;
  rc_condition_t condition = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[1024];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  parse = new rc_parse_state_t(memrefs);
  condset = rc_parse_condset(ref memaddr, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(memaddr), 0);

  condition = condset.conditions;
  while (condition.next != null)
    condition = condition.next;


  ASSERT_NUM_EQUALS(condition.optimized_comparator, RC_PROCESSING_COMPARE_DEFAULT);
    }

    static void test_evaluate_condition_float(string memaddr, int expected_result)
    {
  rc_condition_t self = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[512];
  rc_memrefs_t memrefs = new rc_memrefs_t();
  int ret = default;
  byte[] ram = {0x00, 0x00, 0x00, 0x40, 0x83, 0x49, 0x0F, 0xDB};
  memory_t memory = new memory_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  parse = new rc_parse_state_t(memrefs);
  self = rc_parse_condition(ref memaddr, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(memaddr), 0);

  ret = evaluate_condition(self, memory, memrefs);

  if (expected_result != 0) {
    ASSERT_NUM_EQUALS(ret, 1);
  } else {
    ASSERT_NUM_EQUALS(ret, 0);
  }
    }

    public static void test_condition_compare_delta()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condition_t cond = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[512];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  string cond_str = "0xH0001>d0xH0001";

  parse = new rc_parse_state_t(memrefs);
  cond = rc_parse_condition(ref cond_str, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(cond_str), 0);
  memory.ram = ram;
  memory.size = (int)(ram.Length);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x11);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x12);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);
    }

    public static void test_condition_delta_24bit()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condition_t cond = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[512];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  string cond_str = "0xW0001>d0xW0001";

  parse = new rc_parse_state_t(memrefs);
  cond = rc_parse_condition(ref cond_str, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(cond_str), 0);
  memory.ram = ram;
  memory.size = (int)(ram.Length);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x11);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x12);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ram[4] = (byte)(0xAC);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x11);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[4] = (byte)(0xAD);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);
    }

    public static void test_condition_prior_24bit()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condition_t cond = null;
  rc_parse_state_t parse = null;
  char[] buffer = new char[512];
  rc_memrefs_t memrefs = new rc_memrefs_t();

  string cond_str = "0xW0001>p0xW0001";

  parse = new rc_parse_state_t(memrefs);
  cond = rc_parse_condition(ref cond_str, parse);

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_NUM_EQUALS(ch0(cond_str), 0);
  memory.ram = ram;
  memory.size = (int)(ram.Length);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ram[1] = (byte)(0x11);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[1] = (byte)(0x12);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ram[4] = (byte)(0xAC);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ram[4] = (byte)(0xAD);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 1);


  ram[1] = (byte)(0x11);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[4] = (byte)(0xAE);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);


  ram[4] = (byte)(0xAF);
  ASSERT_NUM_EQUALS(evaluate_condition(cond, memory, memrefs), 0);
    }

    public static void test_condition()
    {
  


  TEST("test_parse_condition(\"0xH1234=8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("0xH1234=8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"0xH1234==8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("0xH1234==8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"0xH1234!=8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_NE, 0)", () => test_parse_condition("0xH1234!=8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_NE, 0));
  TEST("test_parse_condition(\"0xH1234<8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LT, 0)", () => test_parse_condition("0xH1234<8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LT, 0));
  TEST("test_parse_condition(\"0xH1234<=8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LE, 0)", () => test_parse_condition("0xH1234<=8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LE, 0));
  TEST("test_parse_condition(\"0xH1234>8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_GT, 0)", () => test_parse_condition("0xH1234>8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_GT, 0));
  TEST("test_parse_condition(\"0xH1234>=8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_GE, 0)", () => test_parse_condition("0xH1234>=8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_GE, 0));
  TEST("test_parse_condition(\"0xH1234<8\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LT, 0)", () => test_parse_condition("0xH1234<8", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_LT, 0));
  TEST("test_parse_condition(\"d0xH1234=8\", RC_CONDITION_STANDARD, RC_OPERAND_DELTA, RC_OPERATOR_EQ, 0)", () => test_parse_condition("d0xH1234=8", RC_CONDITION_STANDARD, RC_OPERAND_DELTA, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"p0xH1234=8\", RC_CONDITION_STANDARD, RC_OPERAND_PRIOR, RC_OPERATOR_EQ, 0)", () => test_parse_condition("p0xH1234=8", RC_CONDITION_STANDARD, RC_OPERAND_PRIOR, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"R:0xH1234=8\", RC_CONDITION_RESET_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("R:0xH1234=8", RC_CONDITION_RESET_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"P:0xH1234=8\", RC_CONDITION_PAUSE_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("P:0xH1234=8", RC_CONDITION_PAUSE_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"A:0xH1234=8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0)", () => test_parse_condition("A:0xH1234=8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0));
  TEST("test_parse_condition(\"B:0xH1234=8\", RC_CONDITION_SUB_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0)", () => test_parse_condition("B:0xH1234=8", RC_CONDITION_SUB_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0));
  TEST("test_parse_condition(\"C:0xH1234=8\", RC_CONDITION_ADD_HITS, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("C:0xH1234=8", RC_CONDITION_ADD_HITS, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"D:0xH1234=8\", RC_CONDITION_SUB_HITS, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("D:0xH1234=8", RC_CONDITION_SUB_HITS, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"M:0xH1234=8\", RC_CONDITION_MEASURED, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("M:0xH1234=8", RC_CONDITION_MEASURED, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"G:0xH1234=8\", RC_CONDITION_MEASURED, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("G:0xH1234=8", RC_CONDITION_MEASURED, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"Q:0xH1234=8\", RC_CONDITION_MEASURED_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("Q:0xH1234=8", RC_CONDITION_MEASURED_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"I:0xH1234=8\", RC_CONDITION_ADD_ADDRESS, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0)", () => test_parse_condition("I:0xH1234=8", RC_CONDITION_ADD_ADDRESS, RC_OPERAND_ADDRESS, RC_OPERATOR_NONE, 0));
  TEST("test_parse_condition(\"T:0xH1234=8\", RC_CONDITION_TRIGGER, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("T:0xH1234=8", RC_CONDITION_TRIGGER, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"Z:0xH1234=8\", RC_CONDITION_RESET_NEXT_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0)", () => test_parse_condition("Z:0xH1234=8", RC_CONDITION_RESET_NEXT_IF, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 0));
  TEST("test_parse_condition(\"A:0xH1234*8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_MULT, 0)", () => test_parse_condition("A:0xH1234*8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_MULT, 0));
  TEST("test_parse_condition(\"A:0xH1234/8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_DIV, 0)", () => test_parse_condition("A:0xH1234/8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_DIV, 0));
  TEST("test_parse_condition(\"A:0xH1234&8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_AND, 0)", () => test_parse_condition("A:0xH1234&8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_AND, 0));
  TEST("test_parse_condition(\"A:0xH1234^8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_XOR, 0)", () => test_parse_condition("A:0xH1234^8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_XOR, 0));
  TEST("test_parse_condition(\"A:0xH1234%8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_MOD, 0)", () => test_parse_condition("A:0xH1234%8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_MOD, 0));
  TEST("test_parse_condition(\"A:0xH1234+8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_ADD, 0)", () => test_parse_condition("A:0xH1234+8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_ADD, 0));
  TEST("test_parse_condition(\"A:0xH1234-8\", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_SUB, 0)", () => test_parse_condition("A:0xH1234-8", RC_CONDITION_ADD_SOURCE, RC_OPERAND_ADDRESS, RC_OPERATOR_SUB, 0));
  TEST("test_parse_modifier(\"A:0xH1234\", RC_OPERATOR_NONE, RC_OPERAND_CONST, 1)", () => test_parse_modifier("A:0xH1234", RC_OPERATOR_NONE, RC_OPERAND_CONST, 1));
  TEST("test_parse_modifier(\"A:0xH1234*1\", RC_OPERATOR_MULT, RC_OPERAND_CONST, 1)", () => test_parse_modifier("A:0xH1234*1", RC_OPERATOR_MULT, RC_OPERAND_CONST, 1));
  TEST("test_parse_modifier(\"A:0xH1234*3\", RC_OPERATOR_MULT, RC_OPERAND_CONST, 3)", () => test_parse_modifier("A:0xH1234*3", RC_OPERATOR_MULT, RC_OPERAND_CONST, 3));
  TEST("test_parse_modifier(\"A:0xH1234*f0.5\", RC_OPERATOR_MULT, RC_OPERAND_FP, 0.5)", () => test_parse_modifier("A:0xH1234*f0.5", RC_OPERATOR_MULT, RC_OPERAND_FP, 0.5));
  TEST("test_parse_modifier(\"A:0xH1234*f.5\", RC_OPERATOR_MULT, RC_OPERAND_FP, 0.5)", () => test_parse_modifier("A:0xH1234*f.5", RC_OPERATOR_MULT, RC_OPERAND_FP, 0.5));
  TEST("test_parse_modifier(\"A:0xH1234*-1\", RC_OPERATOR_MULT, RC_OPERAND_CONST, -1)", () => test_parse_modifier("A:0xH1234*-1", RC_OPERATOR_MULT, RC_OPERAND_CONST, -1));
  TEST("test_parse_modifier(\"A:0xH1234*0xH3456\", RC_OPERATOR_MULT, RC_OPERAND_ADDRESS, 0x3456)", () => test_parse_modifier("A:0xH1234*0xH3456", RC_OPERATOR_MULT, RC_OPERAND_ADDRESS, 0x3456));
  TEST("test_parse_modifier(\"A:0xH1234=0\", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0)", () => test_parse_modifier("A:0xH1234=0", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0));
  TEST("test_parse_modifier(\"A:0xH1234!=0xH1234\", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0)", () => test_parse_modifier("A:0xH1234!=0xH1234", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0));
  TEST("test_parse_modifier(\"A:0xH1234=0.60.\", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0)", () => test_parse_modifier("A:0xH1234=0.60.", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0));
  TEST("test_parse_modifier(\"A:0xH1234=0(60)\", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0)", () => test_parse_modifier("A:0xH1234=0(60)", RC_OPERATOR_NONE, RC_OPERAND_CONST, 0));
  TEST("test_parse_condition(\"0xH1234=8(1)\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1)", () => test_parse_condition("0xH1234=8(1)", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1));
  TEST("test_parse_condition(\"0xH1234=8.1.\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1)", () => test_parse_condition("0xH1234=8.1.", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1));
  TEST("test_parse_condition(\"0xH1234=8(1000)\", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1000)", () => test_parse_condition("0xH1234=8(1000)", RC_CONDITION_STANDARD, RC_OPERAND_ADDRESS, RC_OPERATOR_EQ, 1000));
  TEST("test_parse_operands(\"0xH1234=0x80\", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U, RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x80U)", () => test_parse_operands("0xH1234=0x80", RC_OPERAND_ADDRESS, RC_MEMSIZE_8_BITS, 0x1234U, RC_OPERAND_ADDRESS, RC_MEMSIZE_16_BITS, 0x80U));
  TEST("test_parse_operands(\"0xL1234=0xU3456\", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U, RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x3456U)", () => test_parse_operands("0xL1234=0xU3456", RC_OPERAND_ADDRESS, RC_MEMSIZE_LOW, 0x1234U, RC_OPERAND_ADDRESS, RC_MEMSIZE_HIGH, 0x3456U));
  TEST("test_parse_modifier_shorthand(\"A:0xH1234\", RC_CONDITION_ADD_SOURCE)", () => test_parse_modifier_shorthand("A:0xH1234", RC_CONDITION_ADD_SOURCE));
  TEST("test_parse_modifier_shorthand(\"B:0xH1234\", RC_CONDITION_SUB_SOURCE)", () => test_parse_modifier_shorthand("B:0xH1234", RC_CONDITION_SUB_SOURCE));
  TEST("test_parse_modifier_shorthand(\"I:0xH1234\", RC_CONDITION_ADD_ADDRESS)", () => test_parse_modifier_shorthand("I:0xH1234", RC_CONDITION_ADD_ADDRESS));
  TEST("test_parse_condition_error(\"0xH1234==0\", RC_OK)", () => test_parse_condition_error("0xH1234==0", RC_OK));
  TEST("test_parse_condition_error(\"H0x1234==0\", RC_INVALID_CONST_OPERAND)", () => test_parse_condition_error("H0x1234==0", RC_INVALID_CONST_OPERAND));
  TEST("test_parse_condition_error(\"0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"C:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("C:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"N:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("N:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"O:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("O:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"P:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("P:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"R:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("R:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"M:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("M:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"G:0x1234\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("G:0x1234", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"Y:0x1234\", RC_INVALID_CONDITION_TYPE)", () => test_parse_condition_error("Y:0x1234", RC_INVALID_CONDITION_TYPE));
  TEST("test_parse_condition_error(\"0x1234=1.2\", RC_INVALID_REQUIRED_HITS)", () => test_parse_condition_error("0x1234=1.2", RC_INVALID_REQUIRED_HITS));
  TEST("test_parse_condition_error(\"0.1234==0\", RC_INVALID_OPERATOR)", () => test_parse_condition_error("0.1234==0", RC_INVALID_OPERATOR));
  TEST("test_parse_condition_error(\"0==0.1234\", RC_INVALID_REQUIRED_HITS)", () => test_parse_condition_error("0==0.1234", RC_INVALID_REQUIRED_HITS));
  TEST("test_evaluate_condition(\"0xH0001!=0\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1)", () => test_evaluate_condition("0xH0001!=0", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1));
  TEST("test_evaluate_condition(\"0xH0001>0\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1)", () => test_evaluate_condition("0xH0001>0", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1));
  TEST("test_evaluate_condition(\"0xH0001=18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1)", () => test_evaluate_condition("0xH0001=18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1));
  TEST("test_evaluate_condition(\"0xH0001!=18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0)", () => test_evaluate_condition("0xH0001!=18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0));
  TEST("test_evaluate_condition(\"0xH0001<=18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1)", () => test_evaluate_condition("0xH0001<=18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1));
  TEST("test_evaluate_condition(\"0xH0001>=18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1)", () => test_evaluate_condition("0xH0001>=18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 1));
  TEST("test_evaluate_condition(\"0xH0001<18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0)", () => test_evaluate_condition("0xH0001<18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0));
  TEST("test_evaluate_condition(\"0xH0001>18\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0)", () => test_evaluate_condition("0xH0001>18", RC_PROCESSING_COMPARE_MEMREF_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0001=18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0001=18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0001!=18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0001!=18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0001<=18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0001<=18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0001>=18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0001>=18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0001<18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0001<18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0001>18\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0001>18", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0002=52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0002=52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0002!=52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0002!=52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0002<=52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0002<=52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0002>=52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1)", () => test_evaluate_condition("d0xH0002>=52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 1));
  TEST("test_evaluate_condition(\"d0xH0002<52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0002<52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"d0xH0002>52\", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0)", () => test_evaluate_condition("d0xH0002>52", RC_PROCESSING_COMPARE_DELTA_TO_CONST, 0));
  TEST("test_evaluate_condition(\"0xH0001<0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 1)", () => test_evaluate_condition("0xH0001<0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"0xH0001>0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 0)", () => test_evaluate_condition("0xH0001>0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"0xH0001=0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 0)", () => test_evaluate_condition("0xH0001=0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"0xH0001!=0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 1)", () => test_evaluate_condition("0xH0001!=0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"0xH0001=d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0001=d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"0xH0001!=d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0001!=d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0001<=d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0001<=d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"0xH0001>=d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0001>=d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0001<d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0001<d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"0xH0001>d0xH0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0001>d0xH0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0002=d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0002=d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0002!=d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0002!=d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"0xH0002<=d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0002<=d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0002>=d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1)", () => test_evaluate_condition("0xH0002>=d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 1));
  TEST("test_evaluate_condition(\"0xH0002<d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0002<d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"0xH0002>d0xH0002\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0)", () => test_evaluate_condition("0xH0002>d0xH0002", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA, 0));
  TEST("test_evaluate_condition(\"d0xH0001=0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0001=0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"d0xH0001!=0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0001!=0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0001<=0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0001<=0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0001>=0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0001>=0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"d0xH0001<0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0001<0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0001>0xH0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0001>0xH0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"d0xH0002=0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0002=0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0002!=0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0002!=0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"d0xH0002<=0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0002<=0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0002>=0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1)", () => test_evaluate_condition("d0xH0002>=0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 1));
  TEST("test_evaluate_condition(\"d0xH0002<0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0002<0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"d0xH0002>0xH0002\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0)", () => test_evaluate_condition("d0xH0002>0xH0002", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF, 0));
  TEST("test_evaluate_condition(\"0xM0001=1\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 0)", () => test_evaluate_condition("0xM0001=1", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"0xM0001!=1\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 1)", () => test_evaluate_condition("0xM0001!=1", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xK0001=2\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 1)", () => test_evaluate_condition("0xK0001=2", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xK0001!=2\", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 0)", () => test_evaluate_condition("0xK0001!=2", RC_PROCESSING_COMPARE_MEMREF_TO_CONST_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"d0xM0001=1\", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 1)", () => test_evaluate_condition("d0xM0001=1", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"d0xM0001!=1\", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 0)", () => test_evaluate_condition("d0xM0001!=1", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"d0xM0002=1\", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 0)", () => test_evaluate_condition("d0xM0002=1", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"d0xM0002!=1\", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 1)", () => test_evaluate_condition("d0xM0002!=1", RC_PROCESSING_COMPARE_DELTA_TO_CONST_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xM0001=0xN0001\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0)", () => test_evaluate_condition("0xM0001=0xN0001", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"0xM0001!=0xN0001\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1)", () => test_evaluate_condition("0xM0001!=0xN0001", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xM0001=0xH0000\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1)", () => test_evaluate_condition("0xM0001=0xH0000", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xM0001!=0xH0000\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0)", () => test_evaluate_condition("0xM0001!=0xH0000", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"0xH0000=0xM0001\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1)", () => test_evaluate_condition("0xH0000=0xM0001", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xH0000!=0xM0001\", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0)", () => test_evaluate_condition("0xH0000!=0xM0001", RC_PROCESSING_COMPARE_MEMREF_TO_MEMREF_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"0xM0001=d0xN0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED, 1)", () => test_evaluate_condition("0xM0001=d0xN0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"0xM0001!=d0xN0001\", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED, 0)", () => test_evaluate_condition("0xM0001!=d0xN0001", RC_PROCESSING_COMPARE_MEMREF_TO_DELTA_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"d0xM0001=0xN0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED, 1)", () => test_evaluate_condition("d0xM0001=0xN0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED, 1));
  TEST("test_evaluate_condition(\"d0xM0001!=0xN0001\", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED, 0)", () => test_evaluate_condition("d0xM0001!=0xN0001", RC_PROCESSING_COMPARE_DELTA_TO_MEMREF_TRANSFORMED, 0));
  TEST("test_evaluate_condition(\"0xH0001=0xH0001\", RC_PROCESSING_COMPARE_ALWAYS_TRUE, 1)", () => test_evaluate_condition("0xH0001=0xH0001", RC_PROCESSING_COMPARE_ALWAYS_TRUE, 1));
  TEST("test_evaluate_condition(\"0xH0001!=0xH0001\", RC_PROCESSING_COMPARE_ALWAYS_FALSE, 0)", () => test_evaluate_condition("0xH0001!=0xH0001", RC_PROCESSING_COMPARE_ALWAYS_FALSE, 0));
  TEST("test_evaluate_condition(\"1=1\", RC_PROCESSING_COMPARE_ALWAYS_TRUE, 1)", () => test_evaluate_condition("1=1", RC_PROCESSING_COMPARE_ALWAYS_TRUE, 1));
  TEST("test_evaluate_condition(\"0=1\", RC_PROCESSING_COMPARE_ALWAYS_FALSE, 0)", () => test_evaluate_condition("0=1", RC_PROCESSING_COMPARE_ALWAYS_FALSE, 0));
  TEST("test_default_comparator(\"I:0xH0000_0xH0001=0\")", () => test_default_comparator("I:0xH0000_0xH0001=0"));
  TEST("test_default_comparator(\"fF0001=f2.0\")", () => test_default_comparator("fF0001=f2.0"));
  TEST("test_default_comparator(\"p0xH0001=0\")", () => test_default_comparator("p0xH0001=0"));
  TEST("test_default_comparator(\"b0xH0001=0\")", () => test_default_comparator("b0xH0001=0"));
  TEST("test_default_comparator(\"~0xH0001=0\")", () => test_default_comparator("~0xH0001=0"));
  TEST("test_default_comparator(\"d0xH0001=0x 0001\")", () => test_default_comparator("d0xH0001=0x 0001"));
  TEST("test_default_comparator(\"0xH0001=d0x 0001\")", () => test_default_comparator("0xH0001=d0x 0001"));
  TEST("test_default_comparator(\"d0xH0001=0xH0002\")", () => test_default_comparator("d0xH0001=0xH0002"));
  TEST("test_default_comparator(\"0xH0001=d0xH0002\")", () => test_default_comparator("0xH0001=d0xH0002"));
  TEST("test_evaluate_condition_float(\"fF0000=f2.0\", 1)", () => test_evaluate_condition_float("fF0000=f2.0", 1));
  TEST("test_evaluate_condition_float(\"fF0000!=f2.0\", 0)", () => test_evaluate_condition_float("fF0000!=f2.0", 0));
  TEST("test_evaluate_condition_float(\"fF0000<=f2.0\", 1)", () => test_evaluate_condition_float("fF0000<=f2.0", 1));
  TEST("test_evaluate_condition_float(\"fF0000>=f2.0\", 1)", () => test_evaluate_condition_float("fF0000>=f2.0", 1));
  TEST("test_evaluate_condition_float(\"fF0000<f2.0\", 0)", () => test_evaluate_condition_float("fF0000<f2.0", 0));
  TEST("test_evaluate_condition_float(\"fF0000>f2.0\", 0)", () => test_evaluate_condition_float("fF0000>f2.0", 0));
  TEST("test_evaluate_condition_float(\"fF0000<f1.999999\", 0)", () => test_evaluate_condition_float("fF0000<f1.999999", 0));
  TEST("test_evaluate_condition_float(\"fF0000>f1.999999\", 1)", () => test_evaluate_condition_float("fF0000>f1.999999", 1));
  TEST("test_evaluate_condition_float(\"fF0000<f2.000001\", 1)", () => test_evaluate_condition_float("fF0000<f2.000001", 1));
  TEST("test_evaluate_condition_float(\"fF0000>f2.000001\", 0)", () => test_evaluate_condition_float("fF0000>f2.000001", 0));
  TEST("test_evaluate_condition_float(\"fF0000=2\", 1)", () => test_evaluate_condition_float("fF0000=2", 1));
  TEST("test_evaluate_condition_float(\"fF0000!=2\", 0)", () => test_evaluate_condition_float("fF0000!=2", 0));
  TEST("test_evaluate_condition_float(\"fF0000<=2\", 1)", () => test_evaluate_condition_float("fF0000<=2", 1));
  TEST("test_evaluate_condition_float(\"fF0000>=2\", 1)", () => test_evaluate_condition_float("fF0000>=2", 1));
  TEST("test_evaluate_condition_float(\"fF0000<2\", 0)", () => test_evaluate_condition_float("fF0000<2", 0));
  TEST("test_evaluate_condition_float(\"fF0000>2\", 0)", () => test_evaluate_condition_float("fF0000>2", 0));
  TEST("test_evaluate_condition_float(\"fM0004=f6.283185\", 1)", () => test_evaluate_condition_float("fM0004=f6.283185", 1));
  TEST("test_evaluate_condition_float(\"fM0004!=f6.283185\", 0)", () => test_evaluate_condition_float("fM0004!=f6.283185", 0));
  TEST("test_evaluate_condition_float(\"fM0004<=f6.283185\", 1)", () => test_evaluate_condition_float("fM0004<=f6.283185", 1));
  TEST("test_evaluate_condition_float(\"fM0004>=f6.283185\", 1)", () => test_evaluate_condition_float("fM0004>=f6.283185", 1));
  TEST("test_evaluate_condition_float(\"fM0004<f6.283185\", 0)", () => test_evaluate_condition_float("fM0004<f6.283185", 0));
  TEST("test_evaluate_condition_float(\"fM0004>f6.283185\", 0)", () => test_evaluate_condition_float("fM0004>f6.283185", 0));
  TEST("test_evaluate_condition_float(\"fM0004<f6.283183\", 0)", () => test_evaluate_condition_float("fM0004<f6.283183", 0));
  TEST("test_evaluate_condition_float(\"fM0004>f6.283183\", 1)", () => test_evaluate_condition_float("fM0004>f6.283183", 1));
  TEST("test_evaluate_condition_float(\"fM0004<f6.283187\", 1)", () => test_evaluate_condition_float("fM0004<f6.283187", 1));
  TEST("test_evaluate_condition_float(\"fM0004>f6.283187\", 0)", () => test_evaluate_condition_float("fM0004>f6.283187", 0));
  TEST("test_evaluate_condition_float(\"fM0004=6\", 0)", () => test_evaluate_condition_float("fM0004=6", 0));
  TEST("test_evaluate_condition_float(\"fM0004!=6\", 1)", () => test_evaluate_condition_float("fM0004!=6", 1));
  TEST("test_evaluate_condition_float(\"fM0004<=6\", 0)", () => test_evaluate_condition_float("fM0004<=6", 0));
  TEST("test_evaluate_condition_float(\"fM0004>=6\", 1)", () => test_evaluate_condition_float("fM0004>=6", 1));
  TEST("test_evaluate_condition_float(\"fM0004<6\", 0)", () => test_evaluate_condition_float("fM0004<6", 0));
  TEST("test_evaluate_condition_float(\"fM0004>6\", 1)", () => test_evaluate_condition_float("fM0004>6", 1));
  TEST("test_evaluate_condition_float(\"fF0000==fF0000\", 1)", () => test_evaluate_condition_float("fF0000==fF0000", 1));
  TEST("test_evaluate_condition_float(\"fF0000!=fF0000\", 0)", () => test_evaluate_condition_float("fF0000!=fF0000", 0));
  TEST("test_evaluate_condition_float(\"fF0000==fM0004\", 0)", () => test_evaluate_condition_float("fF0000==fM0004", 0));
  TEST("test_evaluate_condition_float(\"fF0000!=fM0004\", 1)", () => test_evaluate_condition_float("fF0000!=fM0004", 1));
  TEST("test_evaluate_condition_float(\"fF0000<fM0004\", 1)", () => test_evaluate_condition_float("fF0000<fM0004", 1));
  TEST("test_evaluate_condition_float(\"fF0000>fM0004\", 0)", () => test_evaluate_condition_float("fF0000>fM0004", 0));
  TEST("test_condition_compare_delta", () => test_condition_compare_delta());
  TEST("test_condition_delta_24bit", () => test_condition_delta_24bit());
  TEST("test_condition_prior_24bit", () => test_condition_prior_24bit());
    }

}
