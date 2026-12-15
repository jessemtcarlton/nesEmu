// Translated from rcheevos test_rc_condset.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_condset
{
    static void _assert_parse_condset(ref rc_condset_t condset, rc_memrefs_t memrefs, object buffer, string memaddr)
    {
  rc_parse_state_t parse = null;
  int size = default;

  parse = new rc_parse_state_t(memrefs);

  condset = rc_parse_condset(ref memaddr, parse);
  size = parse.offset;

  ASSERT_NUM_GREATER_EQUALS(size, 0);
  ASSERT_PTR_NOT_NULL(condset);
    }

    static void _assert_evaluate_condset(rc_condset_t condset, rc_memrefs_t memrefs, memory_t memory, int expected_result)
    {
  int result = default;
  rc_eval_state_t eval_state = new rc_eval_state_t();

  eval_state.read_memory = read_memory;
  eval_state.read_memory_userdata = memory;

  rc_update_memref_values(memrefs, eval_state);

  result = rc_test_condset(condset, eval_state);


  if (eval_state.was_reset != 0)
    rc_reset_condset(condset);

  ASSERT_NUM_EQUALS(result, expected_result);
    }

    static rc_condition_t condset_get_cond(rc_condset_t condset, int cond_index)
    {
  rc_condition_t cond = condset.conditions;

  while (cond_index-- != 0) {
    if (cond == null)
      break;

    cond = cond.next;
  }

  return cond;
    }

    static void _assert_hit_count(rc_condset_t condset, int cond_index, uint expected_hit_count)
    {
  rc_condition_t cond = condset_get_cond(condset, cond_index);
  ASSERT_PTR_NOT_NULL(cond);

  ASSERT_NUM_EQUALS(cond.current_hits, expected_hit_count);
    }

    public static void test_hitcount_increment_when_true()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18");
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1U);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2U);
    }

    public static void test_hitcount_does_not_increment_when_false()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001!=18");
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0U);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0U);
    }

    public static void test_hitcount_target()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=20(2)_0xH0002=52");
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);

  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);

  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 4);


  ram[1] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 5);
    }

    static void test_hitcount_two_conditions(string memaddr, int expected_result, uint expected_hitcount1, uint expected_hitcount2)
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, memaddr);
  _assert_evaluate_condset(condset, memrefs, memory, expected_result);
  _assert_hit_count(condset, 0, expected_hitcount1);
  _assert_hit_count(condset, 1, expected_hitcount2);
    }

    static void test_hitcount_three_conditions(string memaddr, int expected_result, uint expected_hitcount1, uint expected_hitcount2, uint expected_hitcount3)
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, memaddr);
  _assert_evaluate_condset(condset, memrefs, memory, expected_result);
  _assert_hit_count(condset, 0, expected_hitcount1);
  _assert_hit_count(condset, 1, expected_hitcount2);
  _assert_hit_count(condset, 2, expected_hitcount3);
    }

    public static void test_pauseif()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18_P:0xH0002=52_P:0xL0x0004=6");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);


  ram[4] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_pauseif_hitcount_one()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18_P:0xH0002=52.1.");

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
    }

    public static void test_pauseif_hitcount_two()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18_P:0xH0002=52.2.");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_pauseif_hitcount_with_reset()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18_P:0xH0002=52.1._R:0xH0003=1");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_pauseif_resetnextif()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0002=0_0xH0001=18_Z:0xH0003=1_N:0xH0000=0_P:0xH0002=25.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 0);


  ram[2] = (byte)(25);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 2);
  _assert_hit_count(condset, 4, 1);


  ram[2] = (byte)(10);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 3);
  _assert_hit_count(condset, 4, 1);


  ram[3] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 0);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 0);
    }

    public static void test_pauseif_does_not_increment_hits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18(2)_0xH0002=52_P:0xL0004=4");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_pauseif_delta_updated()
    {
  byte[] ram = {0x00, 0x00, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "P:0xH0001=1_d0xH0002=60");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[1] = (byte)(1);
  ram[2] = (byte)(44);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(60);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);


  ram[1] = (byte)(0);
  ram[2] = (byte)(97);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
    }

    public static void test_pauseif_indirect_delta_updated()
    {
  byte[] ram = {0x00, 0x00, 0x34, 0x3C, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "P:0xH0001=1_I:0xH0000_d0xH0002=60");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 2, 0);


  ram[1] = (byte)(1);
  ram[2] = (byte)(44);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 2, 0);


  ram[1] = (byte)(0);
  ram[3] = (byte)(97);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 2, 1);
    }

    public static void test_pauseif_short_circuit()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);











  _assert_parse_condset(ref condset, memrefs, buffer, "P:0xH0001=1_P:0xH0002=1.3._0xH0003=1.4.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 2);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 2);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 3);


  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 3);
    }

    public static void test_resetif()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18_R:0xH0002=50_R:0xL0x0004=4");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);

  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);


  ram[2] = (byte)(50);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);


  ram[2] = (byte)(52);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_resetif_cond_with_hittarget()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18(2)_0xH0002=52_R:0xL0004=4");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);

  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_resetif_hitcount()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18(2)_0xH0002=52_R:0xL0004=4.2.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);

  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 1);
  ASSERT_NUM_EQUALS(condset_get_cond(condset, 2).is_true, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);

  ASSERT_NUM_EQUALS(condset_get_cond(condset, 2).is_true, 3);
    }

    public static void test_resetif_hitcount_one()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18(2)_0xH0002=52_R:0xL0004=4.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);

  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
    }

    public static void test_resetif_hitcount_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=18_R:0xL0004=6(3)");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  ASSERT_NUM_EQUALS(condset_get_cond(condset, 0).is_true, 1);
  ASSERT_NUM_EQUALS(condset_get_cond(condset, 1).is_true, 1);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  ASSERT_NUM_EQUALS(condset_get_cond(condset, 0).is_true, 1);

  ASSERT_NUM_EQUALS(condset_get_cond(condset, 1).is_true, 2);
    }

    public static void test_pauseif_resetif_hitcounts()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=18(2)_R:0xH0002=50_P:0xL0004=4");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);


  ram[2] = (byte)(50);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);


  ram[2] = (byte)(52);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
    }

    public static void test_resetnextif()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_0xH0001=18(2)_0xH0002=52.4.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 3);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 4);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 4);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 4);
    }

    public static void test_resetnextif_non_hitcount_condition()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_0xH0001=18_0xH0002=52.4.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 4);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 4);


  ram[4] = (byte)(0x56);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 4);
    }

    public static void test_resetnextif_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_C:0xH0001=18_0xU0003=10(4)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(0x54);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 3);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_addhits_chain()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);








  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_C:0xH0001=18_Z:0xL0004=5_C:0xH0000=0_0xU0003=10(6)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 1);
  _assert_hit_count(condset, 5, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 2);
  _assert_hit_count(condset, 4, 2);
  _assert_hit_count(condset, 5, 1);


  ram[4] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 3);
  _assert_hit_count(condset, 5, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 4);
  _assert_hit_count(condset, 5, 1);
    }

    public static void test_resetnextif_addhits_chain_total()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);







  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=18_C:0xH0000=0_Z:0xL0004=4_0xU0003=10(6)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 1);
    }

    public static void test_resetnextif_using_andnext()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH0001=18_Z:0xL0004=4_0xU0003=10(3)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_andnext()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_N:0xH0001=18_0xU0003=10(3)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[3] = (byte)(0x86);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[3] = (byte)(0xA0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_andnext_hitchain()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_N:0xH0001=18.2._0xU0003=10(3)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_andnext_chain()
    {
  byte[] ram = { 0x00, 0x00, 0x00, 0x01, 0x00 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xH0001!=0_N:0xH0002=0_Z:0xH0001=0.2._0xH0003=1.5.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 2);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 0);
    }

    public static void test_resetnextif_addaddress_andnext_chain()
    {
  byte[] ram = { 0x00, 0x00, 0x00, 0x01, 0x00 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);










  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0004_Z:0xH0001!=0_N:0xH0002=0_A:0xH0004_Z:0xH0001=0.2._A:0xH0004_0xH0003=1.5._T:0xH0003=6");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 4, 1);
  _assert_hit_count(condset, 6, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 4, 0);
  _assert_hit_count(condset, 6, 2);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 4, 1);
  _assert_hit_count(condset, 6, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 4, 2);
  _assert_hit_count(condset, 6, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 6);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 4, 0);
  _assert_hit_count(condset, 6, 5);


  ram[1] = (byte)(0);
  ram[3] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 6);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 4, 1);
  _assert_hit_count(condset, 6, 5);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 7);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 4, 0);
  _assert_hit_count(condset, 6, 5);
    }

    public static void test_resetnextif_addaddress()
    {
  byte[] ram = {0x00, 0x00, 0x02, 0x03, 0x04};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000_Z:0xH0001=1_I:0xH0000_0xH0002=2(3)_0xH0004=4.8.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 2);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 3);


  ram[3] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 4);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 5);


  ram[0] = (byte)(0);
  ram[2] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 6);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 7);
    }

    public static void test_resetnextif_chain()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_Z:0xH0001=1_0xU0003=10(3)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 3);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_chain_andnext()
    {
  byte[] ram = {0x00, 0x00, 0x01};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);







  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH0000=0_Z:0xH0001=1_N:0xH0000=1_Z:0xH0001=1_0xH0002=1.5.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 1);


  ram[0] = (byte)(ram[1] = 1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 0);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 1);


  ram[0] = (byte)(0);
  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 2);
    }

    public static void test_resetnextif_chain_with_hits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);






  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xL0004=4_Z:0xH0001=1(2)_0xU0003=10(8)_0xH0002=52.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 3);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 4);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 5);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 6);
  _assert_hit_count(condset, 3, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 1);


  ram[4] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_resetnextif_pause_lock()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_condset(ref condset, memrefs, buffer, "Z:0xH0002=1_P:0xH0001=1(1)");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 0);
    }

    public static void test_resetnextif_unfinished()
    {
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[512];

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=0_Z:0xH0002=22");

  ASSERT_NUM_EQUALS(condset.num_other_conditions, 2);
    }

    public static void test_addsource()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001=0_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_overflow()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001=0_0xH0002=22");


  ram[2] = (byte)(0xF0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(0x32);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);



  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0002=0_0xH0001=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(14);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(28);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_subsource_legacy_garbage()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);



  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0002=0xH0000_0xH0001=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(14);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(28);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_subsource_overflow()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0002=0_0xH0001=14");


  ram[2] = (byte)(8);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(0xFA);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addsource_subsource()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001=0_B:0xL0002=0_0xL0004=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[1] = (byte)(12);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);


  ram[4] = (byte)(0x12);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);


  ram[2] = (byte)(1);
  ram[4] = (byte)(15);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 2);
    }

    public static void test_addsource_multiply()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001*3_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(19);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_subsource_multiply()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0001*3_0xH0002=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(32);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(17);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_multiply_fraction()
    {
  byte[] ram = {0x00, 0x08, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001*f0.75_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(15);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_multiply_address()
    {
  byte[] ram = {0x00, 0x06, 0x04, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001*0xH00000_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[0] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(19);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_divide()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001/3_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(14);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_compare_percentage()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001*f0.5_0<0xH0000");


  _assert_evaluate_condset(condset, memrefs, memory, 0);

  ram[0] = (byte)(2); _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[0] = (byte)(4); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[1] = (byte)(7); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[0] = (byte)(3); _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource_divide()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0001/3_0xH0002=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(14);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_divide_address()
    {
  byte[] ram = {0x00, 0x06, 0x10, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001/0xH00000_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(21);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_divide_self()
    {
  byte[] ram = {0x00, 0x06, 0x10, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001/0xH00001_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(21);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_mask()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001&h7_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0x74);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_xor()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001^h5_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(19);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(0x11);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_addsource_float_first()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0xC0, 0x3F};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:fF0004_A:fF0004_A:fF0004_1=f5.5");






  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:fF0004_A:fF0004_A:fF0004_f1.0=f5.5");






  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addsource_float_second()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0xC0, 0x3F};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:1_A:fF0004_A:fF0004_fF0004=f5.5");






  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:1_A:fF0004_A:fF0004_fF0004=f4.5");

  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:1_A:fF0004_A:fF0004_A:fF0004_0=f4.0");

  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_mask()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0001&6_0xH0002=14");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);


  ram[2] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(10);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);


  ram[2] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);
    }

    public static void test_subsource_overflow_comparison_equal()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_0xH0001=0");


  ram[0] = (byte)(1); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(255); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(254);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(255); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource_overflow_comparison_greater()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_0xH0001>256");


  ram[0] = (byte)(1); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(255); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(255); ram[1] = (byte)(254);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_overflow_comparison_greater_or_equal()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_B:1_0xH0001>=256");


  ram[0] = (byte)(1); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(255); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(254);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_overflow_comparison_lesser()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_A:0xH0001_256>256");


  ram[0] = (byte)(1); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(254); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource_overflow_comparison_lesser_or_equal()
    {
  byte[] ram = {0x00, 0x6C, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_A:0xH0001_256>=256");


  ram[0] = (byte)(1); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(254); ram[1] = (byte)(255);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(255); ram[1] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource_float()
    {
  byte[] ram = {0x06, 0x00, 0x00, 0x00, 0x92, 0x44, 0x9A, 0x42};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0x 0000*f1.666667_fF0004>f65.8");


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addsource_bits_change()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xM0001_A:0xN0001_0xO0001=3_A:d0xM0001_A:d0xN0001_d0xO0001=2");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 5, 0);


  ram[1] = (byte)(0x17);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 5, 0);


  ram[1] = (byte)(0x16);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 5, 0);


  ram[1] = (byte)(0x14);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 5, 1);


  ram[1] = (byte)(0x16);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 5, 1);


  ram[1] = (byte)(0x17);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 5, 2);
    }

    public static void test_addsource_bcd()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:b0xH0000*100_b0xH0001>4990");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0x49);
  ram[1] = (byte)(0x89);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(0x99);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0x50);
  ram[1] = (byte)(0x00);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addsource_invert()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:~0xL0000_~0xU0000>20");


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0x49);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(0x99);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(0x51);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_mem_delta()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_d0xH0000=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(15);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_subsource_mem_prior()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:0xH0000_p0xH0000=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(15);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addsource_unfinished()
    {
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[512];

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=0_A:0xH0002=22");

  ASSERT_NUM_EQUALS(condset.num_other_conditions, 1);
  ASSERT_NUM_EQUALS(condset.num_indirect_conditions, 1);
    }

    public static void test_addsource_float_division()
    {
  byte[] ram = { 0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0x80, 0x40 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0000/f4.0_f0.0>f1.4");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(6);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addsource_recall_float_division()
    {
  byte[] ram = {0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0x80, 0x40};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "K:fF0004_A:0xH0000/{recall}_f0.0>f1.4");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(6);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addsource_long_chain()
    {
  // hand-translated: the C version builds the string with snprintf into a malloc'd buffer
  const int cond_count = 1500;
  var sb = new System.Text.StringBuilder();
  for (int i = 0; i < cond_count; i++)
    sb.Append("A:0xH").Append(i.ToString("x4")).Append('_');
  sb.Append("0=500");
  for (int i = 0; i < cond_count; i++)
    sb.Append("_A:d0xH").Append(i.ToString("x4"));
  sb.Append("=499");
  string memaddr = sb.ToString();
  rc_memrefs_t memrefs = new rc_memrefs_t();
  rc_parse_state_t parse = new rc_parse_state_t(memrefs);

  var sw = System.Diagnostics.Stopwatch.StartNew();
  rc_condset_t condset = rc_parse_condset(ref memaddr, parse);
  double elapsed = sw.Elapsed.TotalMilliseconds;

  ASSERT_NUM_GREATER_EQUALS(parse.offset, 0);
  ASSERT_PTR_NOT_NULL(condset);

  /* allow up to 1 full second before this errors. it was taking over 10s when reported */
  ASSERT_NUM_LESS(elapsed, 1000);

  /* each condition and its delta should share a memref */
  ASSERT_NUM_EQUALS(rc_memrefs_count_memrefs(memrefs), cond_count);
  /* one modified memref should be generated for each condition past the first
   * plus one for the final condition: cond_count - 1 + 1 */
  ASSERT_NUM_EQUALS(rc_memrefs_count_modified_memrefs(memrefs), cond_count);
    }

    public static void test_subsource_constant()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:1_0xH0001=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_constant_and_memref()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:1_B:0xH0000_0xH0001=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_float_constant_and_memref()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "B:f1.0_B:0xH0000_0xH0001=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_subsource_recalled_constant_and_memref()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "K:1_B:{recall}_B:0xH0000_0xH0001=10");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=18(2)_0xL0004=6(4)");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);


  rc_reset_condset(condset);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);


  ram[1] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 2);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 3);
    }

    public static void test_addhits_multiple()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=18(2)_0xL0004=6(4)_0xL0004=6(3)");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 3);
    }

    public static void test_addhits_no_target()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);



  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=18_0xH0000=1");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 1);
    }

    public static void test_addhits_with_addsource()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001_C:0xH0002=70_0xH0000=0(2)");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0000=0_A:0xH0001=0_0xH0002=70(2)");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 1);
    }

    public static void test_subhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_condset(ref condset, memrefs, buffer, "D:0xH0001=16(2)_C:0xL0004=6_0=1(4)");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 2);


  ram[1] = (byte)(16);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 4);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 5);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 6);
    }

    public static void test_subhits_below_zero()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_condset(ref condset, memrefs, buffer, "D:0xH0001=18(2)_C:0xL0002=6_0=1(4)");



  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);



  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 3);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 4);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 5);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 6);
    }

    public static void test_addhits_unfinished()
    {
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[512];

  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0001=0_C:0xH0002=22");

  ASSERT_NUM_EQUALS(condset.num_other_conditions, 2);
    }

    public static void test_addhits_float_coercion()
    {
  byte[] ram = { 0x00, 0x06, 0x34, 0xAB, 0x00, 0x00, 0xC0, 0x3F };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0_A:fF0004*10_B:dfF0004*10_A:0_0=1");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[6] = (byte)(0x00);
  ram[7] = (byte)(0x40);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[6] = (byte)(0x06);
  ram[5] = (byte)(0x66);
  ram[4] = (byte)(0x66);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_andnext()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH0001=20_N:0xH0002=20_0xH0003=20.3.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  ram[2] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);


  ram[3] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 2);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 5);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 3);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 6);
  _assert_hit_count(condset, 1, 5);
  _assert_hit_count(condset, 2, 3);


  ram[2] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 7);
  _assert_hit_count(condset, 1, 5);
  _assert_hit_count(condset, 2, 3);
    }

    public static void test_andnext_boundaries()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0000=0_N:0xH0001=20_N:0xH0002=20_0xH0003=20.1._0xH0000=0");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 1);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 2);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 4, 3);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 4, 4);
    }

    public static void test_andnext_resetif()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0000=0_N:0xH0001=20_N:0xH0002=20_R:0xH0003=20");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[2] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[3] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
    }

    public static void test_andnext_pauseif()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "0xH0000=0_N:0xH0001=20_N:0xH0002=20_P:0xH0003=20");


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 1);


  ram[2] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);
  _assert_hit_count(condset, 3, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 2);
  _assert_hit_count(condset, 3, 1);


  ram[3] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 5);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 3);
  _assert_hit_count(condset, 3, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 5);
  _assert_hit_count(condset, 1, 5);
  _assert_hit_count(condset, 2, 4);
  _assert_hit_count(condset, 3, 1);
    }

    public static void test_andnext_addsource()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH0001=0_N:0xH0002=20_0xH0003=20.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[1] = (byte)(ram[2] = 10);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
    }

    public static void test_andnext_addhits()
    {
  byte[] ram = {0x00, 0x00, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH00=1_C:0xH01>d0xH01_N:0=1_0=1.2.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[0] = (byte)(1);
  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);


  ram[1] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);
  _assert_hit_count(condset, 3, 0);
    }

    public static void test_andnext_between_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);











  _assert_parse_condset(ref condset, memrefs, buffer, "C:0xH0001=20.2._N:0xH0002=20.2._0xH0003=20.4.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);



  ram[2] = (byte)(0);
  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);

  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);



  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);
    }

    public static void test_andnext_with_hits_chain()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);













  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH0001=20.1._N:0xH0002=20.1._0xH0003=20.1.");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[2] = (byte)(0);
  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(ram[1] = 0);
  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[3] = (byte)(20);
  ram[2] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  ram[3] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);
    }

    public static void test_andnext_changes_to()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "N:0xH0001=18_d0xH0001!=18");


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_ornext()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "O:0xH0001=20_O:0xH0002=20_0xH0003=20.6.");


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 1);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 2);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 3);


  ram[1] = (byte)(ram[3] = 30);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 4);


  ram[2] = (byte)(30);
  ram[3] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 5);


  ram[3] = (byte)(30);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 4);
  _assert_hit_count(condset, 2, 5);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 5);
  _assert_hit_count(condset, 2, 6);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 5);
  _assert_hit_count(condset, 1, 6);
  _assert_hit_count(condset, 2, 6);
    }

    public static void test_andnext_ornext_interaction()
    {
  byte[] ram = {0, 0, 0, 0, 0};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "O:0xH0001=1_N:0xH0002=1_O:0xH0003=1_0xH0004=1");

  ram[3] = (byte)(0); _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[4] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[3] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[4] = (byte)(0); _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[2] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[1] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[2] = (byte)(0); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[3] = (byte)(0); _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[4] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
  ram[3] = (byte)(1); _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_direct_pointer()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_0xH0000=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[1] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addaddress_direct_pointer_delta()
    {
  byte[] ram = { 0x01, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_d0xH0000=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[1] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_direct_pointer_prior()
    {
  byte[] ram = { 0x01, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_p0xH0000=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[1] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(32);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_direct_pointer_change()
    {
  byte[] ram = { 0x01, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_0xH0000=20_I:0xH0000=0_d0xH0000=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);



  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_pointer()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_pointer_negative()
    {
  byte[] ram = {0x02, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000_0xHFFFFFFFF=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_pointer_out_of_range()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x56, 0x16};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length - 1);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000_0xH0002=22");


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(100);
  _assert_evaluate_condset(condset, memrefs, memory, 0);



  ram[0] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addaddress_indirect_pointer_multiple()
    {
  byte[] ram = {0x01, 0x02, 0x03, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);



  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_0xH0002=22_I:0xH0000=0_0xH0003=23_I:0xH0001=0_0xH0003=24");



  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 5, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 3, 0);
  _assert_hit_count(condset, 5, 0);


  ram[4] = (byte)(23);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 3, 1);
  _assert_hit_count(condset, 5, 0);


  ram[5] = (byte)(24);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 3, 2);
  _assert_hit_count(condset, 5, 1);
    }

    public static void test_addaddress_indirect_pointer_with_delta()
    {
  byte[] ram = { 0x01, 0x02, 0x03, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000*2_0xH0002=22_I:0xH0000*2_d0xH0002=20");


  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 3, 0);


  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 3, 0);


  ram[4] = (byte)(20);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 3, 0);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 3, 1);


  ram[2] = (byte)(20);
  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 3, 1);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 3, 2);
    }

    public static void test_addaddress_indirect_pointer_with_subsource()
    {
  byte[] ram = { 0x01, 0x02, 0x03, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000*2_B:d0xH0002_I:0xH0000*2_0xH0002=20");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(0x22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(0x36);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(0x17);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1);
  ram[4] = (byte)(0x2B);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_pointer_with_subsource_float()
    {
  byte[] ram = { 0x02, 0x05, 0x00, 0x00, 0x42, 0x70, 0x00, 0x00, 0x41, 0xc4, 0x00, 0x00 };

  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0001_B:fB0003_I:0xH0000_fB0002=f15.0");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[8] = (byte)(0x42);
  ram[9] = (byte)(0x34);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0x06);
  ram[1] = (byte)(0x01);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[8] = (byte)(0x41);
  ram[9] = (byte)(0xc4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(0x41);
  ram[5] = (byte)(0x18);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_pointer_from_memory()
    {
  byte[] ram = { 0x01, 0x01, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000+0xH0001_0xH0000=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[1] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_indirect_constant()
    {
  byte[] ram = { 0x01, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:1_0xH0002=22");


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_pointer_data_size_differs_from_pointer_size()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000_0x 0002=22");


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(0);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_double_indirection()
    {
  byte[] ram = {0x01, 0x02, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_I:0xH0000=0_0xH0000=22");


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[1] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_double_indirection_with_delta()
    {
  byte[] ram = { 0, 2, 4 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_I:0xH0000=0_d0xH0000=4");






  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_double_indirection_with_delta_incorrect()
    {
  byte[] ram = { 0, 2, 4 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:d0xH0000=0_I:d0xH0000=0_d0xH0000=4");





  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_adjust_both_sides()
    {
  byte[] ram = {0x02, 0x11, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_0xH0000>d0xH0000");


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2]++;
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[2]--;
  _assert_evaluate_condset(condset, memrefs, memory, 0);




  ram[0] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_adjust_both_sides_different_bases()
    {
  byte[] ram = {0x02, 0x11, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000=0_0xH0000=0xH0001");
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(ram[3]);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(ram[2]);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
    }

    public static void test_addaddress_scaled()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000*2_0xH0000=22");
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[2] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[2] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addaddress_scaled_negative()
    {
  byte[] ram = {0x01, 0x12, 0x34, 0xAB, 0x01};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0004*4294967295_0xH0002=22");
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[1] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[4] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[4] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[1] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addaddress_double_read()
    {
  byte[] ram = {0x01, 0x02, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000+0xH0001_0xH0000=22");
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[3] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[4] = (byte)(22);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[1] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[3] = (byte)(11);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_addaddress_shared_size()
    {
  byte[] ram = { 0x01, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "I:0xH0000*2_0xO0000=1");


  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[2] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 1);


  ram[4] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
    }

    public static void test_prior_sequence()
    {
  byte[] ram = {0x00};
  memory_t memory = new memory_t();
  rc_condset_t condset = null;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_condset(ref condset, memrefs, buffer, "p0xM0000=1_p0xN0000=1_p0xO0000=1");
  _assert_evaluate_condset(condset, memrefs, memory, 0);


  ram[0] = (byte)(1);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 0);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(2);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(3);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 1);
  _assert_hit_count(condset, 1, 0);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(4);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 1);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(5);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 2);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(6);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(7);
  _assert_evaluate_condset(condset, memrefs, memory, 0);
  _assert_hit_count(condset, 0, 3);
  _assert_hit_count(condset, 1, 2);
  _assert_hit_count(condset, 2, 0);


  ram[0] = (byte)(8);
  _assert_evaluate_condset(condset, memrefs, memory, 1);
  _assert_hit_count(condset, 0, 4);
  _assert_hit_count(condset, 1, 3);
  _assert_hit_count(condset, 2, 1);
    }

    public static void test_get_real_operand1()
    {
  rc_condset_t condset = null;
  rc_condition_t condition = null;
  rc_operand_t operand = default;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  _assert_parse_condset(ref condset, memrefs, buffer, "A:0xH1234*100_A:0xH1235*10_M:0xH1236>850");

  condition = condset.conditions;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 0x1234);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 0x1235);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 1);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 0x1236);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);
    }

    public static void test_get_real_operand1_recall()
    {
  rc_condset_t condset = null;
  rc_condition_t condition = null;
  rc_operand_t operand = default;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  _assert_parse_condset(ref condset, memrefs, buffer, "A:1_K:0xH0001_I:{recall}_I:0xH0002_0xH0003=4");

  condition = condset.conditions;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_CONST);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_32_BITS);
  ASSERT_NUM_EQUALS(operand.value.num, 1);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 1);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 1);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_RECALL);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_32_BITS);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 2);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 3);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);
    }

    public static void test_get_real_operand1_indirect_static()
    {
  rc_condset_t condset = null;
  rc_condition_t condition = null;
  rc_operand_t operand = default;
  rc_memrefs_t memrefs = new rc_memrefs_t();
  char[] buffer = new char[2048];

  _assert_parse_condset(ref condset, memrefs, buffer, "I:8_I:0xH0010_0xH0020=2");

  condition = condset.conditions;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_CONST);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_32_BITS);
  ASSERT_NUM_EQUALS(operand.value.num, 8);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 0x0010);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.is_combining, 0);
  operand = rc_condition_get_real_operand1(condition);
  ASSERT_NUM_EQUALS(operand.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(operand.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(operand.value.memref.address, 0x0020);
  ASSERT_NUM_EQUALS(operand.is_combining, 0);
    }

    static void test_ignore_parse_errors(string memaddr, byte is_value, int expected_error)
    {
  string memaddr_test = null;

  rc_preparse_state_t preparse = new rc_preparse_state_t();
  rc_init_preparse_state(preparse);
  preparse.parse.is_value = is_value;

  memaddr_test = memaddr;
  rc_parse_condset(ref memaddr_test, preparse.parse);
  ASSERT_NUM_EQUALS(preparse.parse.offset, expected_error);
  rc_destroy_preparse_state(preparse);

  rc_init_preparse_state(preparse);
  preparse.parse.is_value = is_value;
  preparse.parse.ignore_non_parse_errors = 1;

  memaddr_test = memaddr;
  rc_parse_condset(ref memaddr_test, preparse.parse);
  ASSERT_NUM_GREATER_EQUALS(preparse.parse.offset, 0);
  rc_destroy_preparse_state(preparse);
    }

    public static void test_condset()
    {
  


  TEST("test_hitcount_increment_when_true", () => test_hitcount_increment_when_true());
  TEST("test_hitcount_does_not_increment_when_false", () => test_hitcount_does_not_increment_when_false());
  TEST("test_hitcount_target", () => test_hitcount_target());


  TEST("test_hitcount_two_conditions(\"0xH0001=18_0xH0002=52\", 1, 1, 1)", () => test_hitcount_two_conditions("0xH0001=18_0xH0002=52", 1, 1, 1));
  TEST("test_hitcount_two_conditions(\"0xH0001=18_0xH0002!=52\", 0, 1, 0)", () => test_hitcount_two_conditions("0xH0001=18_0xH0002!=52", 0, 1, 0));
  TEST("test_hitcount_two_conditions(\"0xH0001>18_0xH0002=52\", 0, 0, 1)", () => test_hitcount_two_conditions("0xH0001>18_0xH0002=52", 0, 0, 1));
  TEST("test_hitcount_two_conditions(\"0xH0001<18_0xH0002>52\", 0, 0, 0)", () => test_hitcount_two_conditions("0xH0001<18_0xH0002>52", 0, 0, 0));
  TEST("test_hitcount_three_conditions(\"0xH0001=18_0xH0002=52_0xL0004=6\", 1, 1, 1, 1)", () => test_hitcount_three_conditions("0xH0001=18_0xH0002=52_0xL0004=6", 1, 1, 1, 1));
  TEST("test_hitcount_three_conditions(\"0xH0001=18_0xH0002=52_0xL0004>6\", 0, 1, 1, 0)", () => test_hitcount_three_conditions("0xH0001=18_0xH0002=52_0xL0004>6", 0, 1, 1, 0));
  TEST("test_hitcount_three_conditions(\"0xH0001=18_0xH0002<52_0xL0004=6\", 0, 1, 0, 1)", () => test_hitcount_three_conditions("0xH0001=18_0xH0002<52_0xL0004=6", 0, 1, 0, 1));
  TEST("test_hitcount_three_conditions(\"0xH0001=18_0xH0002<52_0xL0004>6\", 0, 1, 0, 0)", () => test_hitcount_three_conditions("0xH0001=18_0xH0002<52_0xL0004>6", 0, 1, 0, 0));
  TEST("test_hitcount_three_conditions(\"0xH0001>18_0xH0002=52_0xL0004=6\", 0, 0, 1, 1)", () => test_hitcount_three_conditions("0xH0001>18_0xH0002=52_0xL0004=6", 0, 0, 1, 1));
  TEST("test_hitcount_three_conditions(\"0xH0001>18_0xH0002=52_0xL0004>6\", 0, 0, 1, 0)", () => test_hitcount_three_conditions("0xH0001>18_0xH0002=52_0xL0004>6", 0, 0, 1, 0));
  TEST("test_hitcount_three_conditions(\"0xH0001>18_0xH0002<52_0xL0004=6\", 0, 0, 0, 1)", () => test_hitcount_three_conditions("0xH0001>18_0xH0002<52_0xL0004=6", 0, 0, 0, 1));
  TEST("test_hitcount_three_conditions(\"0xH0001>18_0xH0002<52_0xL0004>6\", 0, 0, 0, 0)", () => test_hitcount_three_conditions("0xH0001>18_0xH0002<52_0xL0004>6", 0, 0, 0, 0));
  TEST("test_pauseif", () => test_pauseif());
  TEST("test_pauseif_hitcount_one", () => test_pauseif_hitcount_one());
  TEST("test_pauseif_hitcount_two", () => test_pauseif_hitcount_two());
  TEST("test_pauseif_hitcount_with_reset", () => test_pauseif_hitcount_with_reset());
  TEST("test_pauseif_resetnextif", () => test_pauseif_resetnextif());
  TEST("test_pauseif_does_not_increment_hits", () => test_pauseif_does_not_increment_hits());
  TEST("test_pauseif_delta_updated", () => test_pauseif_delta_updated());
  TEST("test_pauseif_indirect_delta_updated", () => test_pauseif_indirect_delta_updated());
  TEST("test_pauseif_short_circuit", () => test_pauseif_short_circuit());


  TEST("test_resetif", () => test_resetif());
  TEST("test_resetif_cond_with_hittarget", () => test_resetif_cond_with_hittarget());
  TEST("test_resetif_hitcount", () => test_resetif_hitcount());
  TEST("test_resetif_hitcount_one", () => test_resetif_hitcount_one());
  TEST("test_resetif_hitcount_addhits", () => test_resetif_hitcount_addhits());

  TEST("test_pauseif_resetif_hitcounts", () => test_pauseif_resetif_hitcounts());


  TEST("test_resetnextif", () => test_resetnextif());
  TEST("test_resetnextif_non_hitcount_condition", () => test_resetnextif_non_hitcount_condition());
  TEST("test_resetnextif_addhits", () => test_resetnextif_addhits());
  TEST("test_resetnextif_addhits_chain", () => test_resetnextif_addhits_chain());
  TEST("test_resetnextif_addhits_chain_total", () => test_resetnextif_addhits_chain_total());
  TEST("test_resetnextif_using_andnext", () => test_resetnextif_using_andnext());
  TEST("test_resetnextif_andnext", () => test_resetnextif_andnext());
  TEST("test_resetnextif_andnext_chain", () => test_resetnextif_andnext_chain());
  TEST("test_resetnextif_andnext_hitchain", () => test_resetnextif_andnext_hitchain());
  TEST("test_resetnextif_addaddress", () => test_resetnextif_addaddress());
  TEST("test_resetnextif_addaddress_andnext_chain", () => test_resetnextif_addaddress_andnext_chain());
  TEST("test_resetnextif_chain", () => test_resetnextif_chain());
  TEST("test_resetnextif_chain_andnext", () => test_resetnextif_chain_andnext());
  TEST("test_resetnextif_chain_with_hits", () => test_resetnextif_chain_with_hits());
  TEST("test_resetnextif_pause_lock", () => test_resetnextif_pause_lock());
  TEST("test_resetnextif_unfinished", () => test_resetnextif_unfinished());


  TEST("test_addsource", () => test_addsource());
  TEST("test_addsource_overflow", () => test_addsource_overflow());
  TEST("test_subsource", () => test_subsource());
  TEST("test_subsource_legacy_garbage", () => test_subsource_legacy_garbage());
  TEST("test_subsource_overflow", () => test_subsource_overflow());
  TEST("test_addsource_subsource", () => test_addsource_subsource());
  TEST("test_addsource_multiply", () => test_addsource_multiply());
  TEST("test_subsource_multiply", () => test_subsource_multiply());
  TEST("test_addsource_multiply_fraction", () => test_addsource_multiply_fraction());
  TEST("test_addsource_multiply_address", () => test_addsource_multiply_address());
  TEST("test_addsource_divide", () => test_addsource_divide());
  TEST("test_addsource_divide_address", () => test_addsource_divide_address());
  TEST("test_addsource_divide_self", () => test_addsource_divide_self());
  TEST("test_subsource_divide", () => test_subsource_divide());
  TEST("test_addsource_compare_percentage", () => test_addsource_compare_percentage());
  TEST("test_addsource_mask", () => test_addsource_mask());
  TEST("test_addsource_xor", () => test_addsource_xor());
  TEST("test_addsource_float_first", () => test_addsource_float_first());
  TEST("test_addsource_float_second", () => test_addsource_float_second());
  TEST("test_subsource_mask", () => test_subsource_mask());
  TEST("test_subsource_overflow_comparison_equal", () => test_subsource_overflow_comparison_equal());
  TEST("test_subsource_overflow_comparison_greater", () => test_subsource_overflow_comparison_greater());
  TEST("test_subsource_overflow_comparison_greater_or_equal", () => test_subsource_overflow_comparison_greater_or_equal());
  TEST("test_subsource_overflow_comparison_lesser", () => test_subsource_overflow_comparison_lesser());
  TEST("test_subsource_overflow_comparison_lesser_or_equal", () => test_subsource_overflow_comparison_lesser_or_equal());
  TEST("test_subsource_float", () => test_subsource_float());
  TEST("test_addsource_bits_change", () => test_addsource_bits_change());
  TEST("test_addsource_bcd", () => test_addsource_bcd());
  TEST("test_addsource_invert", () => test_addsource_invert());
  TEST("test_subsource_mem_delta", () => test_subsource_mem_delta());
  TEST("test_subsource_mem_prior", () => test_subsource_mem_prior());
  TEST("test_addsource_unfinished", () => test_addsource_unfinished());
  TEST("test_addsource_float_division", () => test_addsource_float_division());
  TEST("test_addsource_recall_float_division", () => test_addsource_recall_float_division());
  TEST("test_addsource_long_chain", () => test_addsource_long_chain());
  TEST("test_subsource_constant", () => test_subsource_constant());
  TEST("test_subsource_constant_and_memref", () => test_subsource_constant_and_memref());
  TEST("test_subsource_float_constant_and_memref", () => test_subsource_float_constant_and_memref());
  TEST("test_subsource_recalled_constant_and_memref", () => test_subsource_recalled_constant_and_memref());


  TEST("test_addhits", () => test_addhits());
  TEST("test_addhits_no_target", () => test_addhits_no_target());
  TEST("test_addhits_with_addsource", () => test_addhits_with_addsource());
  TEST("test_addhits_multiple", () => test_addhits_multiple());
  TEST("test_subhits", () => test_subhits());
  TEST("test_subhits_below_zero", () => test_subhits_below_zero());
  TEST("test_addhits_unfinished", () => test_addhits_unfinished());
  TEST("test_addhits_float_coercion", () => test_addhits_float_coercion());


  TEST("test_andnext", () => test_andnext());
  TEST("test_andnext_boundaries", () => test_andnext_boundaries());
  TEST("test_andnext_resetif", () => test_andnext_resetif());
  TEST("test_andnext_pauseif", () => test_andnext_pauseif());
  TEST("test_andnext_addsource", () => test_andnext_addsource());
  TEST("test_andnext_addhits", () => test_andnext_addhits());
  TEST("test_andnext_between_addhits", () => test_andnext_between_addhits());
  TEST("test_andnext_with_hits_chain", () => test_andnext_with_hits_chain());
  TEST("test_andnext_changes_to", () => test_andnext_changes_to());


  TEST("test_ornext", () => test_ornext());
  TEST("test_andnext_ornext_interaction", () => test_andnext_ornext_interaction());


  TEST("test_addaddress_direct_pointer", () => test_addaddress_direct_pointer());
  TEST("test_addaddress_direct_pointer_delta", () => test_addaddress_direct_pointer_delta());
  TEST("test_addaddress_direct_pointer_prior", () => test_addaddress_direct_pointer_prior());
  TEST("test_addaddress_direct_pointer_change", () => test_addaddress_direct_pointer_change());
  TEST("test_addaddress_indirect_pointer", () => test_addaddress_indirect_pointer());
  TEST("test_addaddress_indirect_pointer_negative", () => test_addaddress_indirect_pointer_negative());
  TEST("test_addaddress_indirect_pointer_out_of_range", () => test_addaddress_indirect_pointer_out_of_range());
  TEST("test_addaddress_indirect_pointer_multiple", () => test_addaddress_indirect_pointer_multiple());
  TEST("test_addaddress_indirect_pointer_with_delta", () => test_addaddress_indirect_pointer_with_delta());
  TEST("test_addaddress_indirect_pointer_with_subsource", () => test_addaddress_indirect_pointer_with_subsource());
  TEST("test_addaddress_indirect_pointer_with_subsource_float", () => test_addaddress_indirect_pointer_with_subsource_float());
  TEST("test_addaddress_indirect_pointer_from_memory", () => test_addaddress_indirect_pointer_from_memory());
  TEST("test_addaddress_indirect_constant", () => test_addaddress_indirect_constant());
  TEST("test_addaddress_pointer_data_size_differs_from_pointer_size", () => test_addaddress_pointer_data_size_differs_from_pointer_size());
  TEST("test_addaddress_double_indirection", () => test_addaddress_double_indirection());
  TEST("test_addaddress_double_indirection_with_delta", () => test_addaddress_double_indirection_with_delta());
  TEST("test_addaddress_double_indirection_with_delta_incorrect", () => test_addaddress_double_indirection_with_delta_incorrect());
  TEST("test_addaddress_adjust_both_sides", () => test_addaddress_adjust_both_sides());
  TEST("test_addaddress_adjust_both_sides_different_bases", () => test_addaddress_adjust_both_sides_different_bases());
  TEST("test_addaddress_scaled", () => test_addaddress_scaled());
  TEST("test_addaddress_scaled_negative", () => test_addaddress_scaled_negative());
  TEST("test_addaddress_double_read", () => test_addaddress_double_read());
  TEST("test_addaddress_shared_size", () => test_addaddress_shared_size());


  TEST("test_prior_sequence", () => test_prior_sequence());


  TEST("test_get_real_operand1", () => test_get_real_operand1());
  TEST("test_get_real_operand1_recall", () => test_get_real_operand1_recall());
  TEST("test_get_real_operand1_indirect_static", () => test_get_real_operand1_indirect_static());


  TEST("test_ignore_parse_errors(\"M:0x1234=5_M:0x1234=6\", 0, RC_MULTIPLE_MEASURED)", () => test_ignore_parse_errors("M:0x1234=5_M:0x1234=6", 0, RC_MULTIPLE_MEASURED));
  TEST("test_ignore_parse_errors(\"M:0x1234\", 0, RC_INVALID_OPERATOR)", () => test_ignore_parse_errors("M:0x1234", 0, RC_INVALID_OPERATOR));
  TEST("test_ignore_parse_errors(\"M:0x1234=0x2345\", 0, RC_INVALID_MEASURED_TARGET)", () => test_ignore_parse_errors("M:0x1234=0x2345", 0, RC_INVALID_MEASURED_TARGET));
  TEST("test_ignore_parse_errors(\"0x1234=6\", 1, RC_INVALID_VALUE_FLAG)", () => test_ignore_parse_errors("0x1234=6", 1, RC_INVALID_VALUE_FLAG));
  TEST("test_ignore_parse_errors(\"T:0x1234=6\", 1, RC_INVALID_VALUE_FLAG)", () => test_ignore_parse_errors("T:0x1234=6", 1, RC_INVALID_VALUE_FLAG));
  TEST("test_ignore_parse_errors(\"R:0x1234\", 0, RC_INVALID_OPERATOR)", () => test_ignore_parse_errors("R:0x1234", 0, RC_INVALID_OPERATOR));
  TEST("test_ignore_parse_errors(\"K:0x1234<6\", 0, RC_INVALID_OPERATOR)", () => test_ignore_parse_errors("K:0x1234<6", 0, RC_INVALID_OPERATOR));
    }

}
