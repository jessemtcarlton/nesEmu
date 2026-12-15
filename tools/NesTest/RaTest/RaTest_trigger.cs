// Translated from rcheevos test_rc_trigger.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_trigger
{
    static void _assert_parse_trigger(ref rc_trigger_t trigger, object buffer, int buffer_size, string memaddr)
    {
  int size = default;

  size = rc_trigger_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(size, 0);
  ASSERT_NUM_LESS_EQUALS(size + 4, buffer_size);


  trigger = rc_parse_trigger(memaddr);
  ASSERT_PTR_NOT_NULL(trigger);
    }

    static void _assert_evaluate_trigger(rc_trigger_t trigger, memory_t memory, int expected_result)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  int result = default;

  eval_state = rc_init_eval_state(read_memory, memory);

  trigger.state = RC_TRIGGER_STATE_ACTIVE;
  result = rc_test_trigger(trigger, eval_state) == RC_TRIGGER_STATE_TRIGGERED ? 1 : 0;
  ASSERT_NUM_EQUALS(result, expected_result);
    }

    static rc_condition_t trigger_get_cond(rc_trigger_t trigger, int group_index, int cond_index)
    {
  rc_condset_t condset = trigger.requirement;
  rc_condition_t cond = null;

  if (group_index != 0) {
    --group_index;
    condset = trigger.alternative;
    while (group_index-- != 0) {
      if (condset == null)
        break;

      condset = condset.next;
    }
  }

  if (condset == null)
    return null;

  cond = condset.conditions;
  while (cond_index-- != 0) {
    if (cond == null)
      break;

    cond = cond.next;
  }

  return cond;
    }

    static void _assert_hit_count(rc_trigger_t trigger, int group_index, int cond_index, uint expected_hit_count)
    {
  rc_condition_t cond = trigger_get_cond(trigger, group_index, cond_index);
  ASSERT_PTR_NOT_NULL(cond);

  ASSERT_NUM_EQUALS(cond.current_hits, expected_hit_count);
    }

    static int evaluate_trigger(rc_trigger_t self, memory_t memory)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  eval_state = rc_init_eval_state(read_memory, memory);

  return rc_test_trigger(self, eval_state);
    }

    public static void test_alt_groups()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=16S0xH0002=52S0xL0004=6");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 1, 0, 1);
  _assert_hit_count(trigger, 2, 0, 1);


  ram[1] = (byte)(16);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 1, 0, 2);
  _assert_hit_count(trigger, 2, 0, 2);


  ram[4] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2);
  _assert_hit_count(trigger, 1, 0, 3);
  _assert_hit_count(trigger, 2, 0, 2);


  ram[2] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 3);
  _assert_hit_count(trigger, 1, 0, 3);
  _assert_hit_count(trigger, 2, 0, 2);


  ram[4] = (byte)(6);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 4);
  _assert_hit_count(trigger, 1, 0, 3);
  _assert_hit_count(trigger, 2, 0, 3);
    }

    public static void test_empty_core()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "S0xH0002=2S0xL0004=4");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 0);
  _assert_hit_count(trigger, 2, 0, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 1);
  _assert_hit_count(trigger, 2, 0, 0);


  ram[4] = (byte)(4);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 2);
  _assert_hit_count(trigger, 2, 0, 1);


  ram[2] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 2);
  _assert_hit_count(trigger, 2, 0, 2);
    }

    public static void test_empty_alt()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0002=2SS0xL0004=4");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 2, 0, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 2, 0, 0);


  ram[4] = (byte)(4);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2);
  _assert_hit_count(trigger, 2, 0, 1);
    }

    public static void test_empty_last_alt()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0002=2S0xL0004=4S");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[4] = (byte)(4);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2);
  _assert_hit_count(trigger, 1, 0, 1);
    }

    public static void test_empty_all_alts()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0002=2SS");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1);
    }

    public static void test_resetif_in_alt_group()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18(1)_R:0xH0000=1S0xH0002=52(1)S0xL0004=6(1)_R:0xH0000=2");


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 0, 0U);


  ram[0] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);


  ram[0] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 0, 0U);
    }

    public static void test_pauseif_in_alt_group()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_P:0xH0000=1S0xH0002=52S0xL0004=6_P:0xH0000=2");


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 1, 0, 2U);
  _assert_hit_count(trigger, 2, 0, 2U);


  ram[0] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2U);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 3U);


  ram[0] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  _assert_hit_count(trigger, 1, 0, 4U);
  _assert_hit_count(trigger, 2, 0, 3U);
    }

    public static void test_pauseif_resetif_in_alt_group()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0000=0.1._0xH0003=2SP:0xH0001=18_R:0xH0002=52");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[1] = (byte)(16);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);


  ram[0] = (byte)(0);
  ram[1] = (byte)(18);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[3] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[1] = (byte)(16);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);


  ram[2] = (byte)(30);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1U);
    }

    public static void test_pauseif_hitcount_with_reset()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_P:0xH0002=52.1._R:0xH0003=1SR:0xH0003=2");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[2] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[3] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 0, 1, 0);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 1, 0, 0);


  ram[3] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 0, 1, 0);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 1, 0, 0);
    }

    public static void test_measured()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(3)");
  ASSERT_NUM_EQUALS(trigger.measured_as_percent, 0);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_as_percent()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "G:0xH0002=52(3)");
  ASSERT_NUM_EQUALS(trigger.measured_as_percent, 1);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_comparison()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002>=80");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0x34U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[2] = (byte)(79);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 79U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[2] = (byte)(80);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 80U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[2] = (byte)(255);
  trigger.state = RC_TRIGGER_STATE_ACTIVE;
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 255U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);
    }

    public static void test_measured_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "C:0xH0001=10_M:0xH0002=10(5)");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 0, 1, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[2] = (byte)(10);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[1] = (byte)(10);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[2] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[1] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[1] = (byte)(10);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);
    }

    public static void test_measured_indirect()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[384];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "I:0xH0000_M:0xH0002=52(3)");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[2] = (byte)(30);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_multiple()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "SM:0xH0002=52(3)SM:0xH0003=17(3)");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[2] = (byte)(9);
  ram[3] = (byte)(17);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[2] = (byte)(52);
  ram[3] = (byte)(8);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 2U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[3] = (byte)(17);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_multiple_with_hitcount_in_core()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18(7)SM:0xH0002=52(3)SM:0xH0003=17(3)");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);



  ram[2] = (byte)(9);
  ram[3] = (byte)(17);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_while_paused()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(3)_P:0xH0001=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
    }

    public static void test_measured_while_paused_multiple()
    {
  byte[] ram = {0x00, 0x00, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "SM:0xH0002=52(6)_P:0xM0001=1SM:0xH0000=0(6)_P:0xN0001=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  ram[1] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 2U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  ram[1] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 2U);
  _assert_hit_count(trigger, 2, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);


  ram[1] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 6U);
    }

    public static void test_measured_while_paused_reset_alt()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(3)_P:0xH0001=1SR:0xH0003=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[3] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
    }

    public static void test_measured_while_paused_reset_core()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "R:0xH0003=1SM:0xH0002=52(3)_P:0xH0001=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[3] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
    }

    public static void test_measured_while_paused_reset_non_hitcount()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=99_P:0xH0001=1SR:0xH0003=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 99U);


  ram[1] = (byte)(1);
  ram[2] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 60U);
    }

    public static void test_measured_while_paused_extra_alts()
    {
  byte[] ram = { 0x00, 0x00, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "SM:0xH0002=99_P:0xH0001=1S0xH0003=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 99U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 99U);


  ram[2] = (byte)(61);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 52U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 99U);


  ram[1] = (byte)(0);
  ram[2] = (byte)(63);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 63U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 99U);
    }

    public static void test_measured_reset_hitcount()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(3)_P:0xH0001=1_R:0xH0003=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[3] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
    }

    public static void test_measured_reset_comparison()
    {
  byte[] ram = {0x00, 0x12, 0x02, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002>=10_P:0xH0001=1_R:0xH0003=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 10U);


  ram[2] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);


  ram[1] = (byte)(1);
  ram[2] = (byte)(4);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 4U);


  ram[3] = (byte)(0);
  ram[2] = (byte)(5);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 5U);


  ram[3] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.measured_value, 5U);
    }

    public static void test_measured_if()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(3)_Q:0xH0000=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_measured_if_comparison()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002>=80_Q:0xH0000=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0x34U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[2] = (byte)(79);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 79U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[0] = (byte)(0);
  ram[2] = (byte)(80);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 80U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 80U);
    }

    public static void test_measured_if_multiple_measured()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "SM:0xH0002=52(5)_Q:0xH0000=1SM:0xH0003=17(5)_Q:0xH0000=2");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[2] = (byte)(9);
  ram[3] = (byte)(17);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 1U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[2] = (byte)(52);
  ram[3] = (byte)(8);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 2U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 3U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 4U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 1, 0, 5U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 1, 0, 5U);
  _assert_hit_count(trigger, 2, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);
    }

    public static void test_measured_if_multiple_measured_if()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "M:0xH0002=52(5)_Q:0xH0000=1_Q:0xH0001=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 0, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 0, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 5U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 5U);
    }

    public static void test_measured_if_while_paused()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);



  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "Q:0xH0000=1_M:0xH0002=52(3)_P:0xH0001=1");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);


  ram[0] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
    }

    public static void test_measured_trigger()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "R:0xH0000!=0SM:0xH0002=52(3)ST:0=1");
  ASSERT_NUM_EQUALS(trigger.measured_as_percent, 0);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 1, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  _assert_hit_count(trigger, 1, 0, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 0U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 1, 0, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 1, 0, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
  _assert_hit_count(trigger, 1, 0, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 3U);
    }

    public static void test_resetnextif_trigger()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);





  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "Z:0xH0002=1_0xH0001=1.1._T:0xH0003=0");


  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
    }

    public static void test_evaluate_trigger_inactive()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_0xH0002<=52_R:0xL0004=4");
  trigger.state = RC_TRIGGER_STATE_INACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ram[2] = (byte)(24);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);


  ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);


  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 0, 1, 0U);


  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.value.memref.value.value, 24U);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.value.memref.value.changed, 0);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.value.memref.value.prior, 52U);


  ram[4] = (byte)(4);
  trigger_get_cond(trigger, 0, 0).current_hits = 1U;
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  _assert_hit_count(trigger, 0, 0, 1U);
    }

    public static void test_evaluate_trigger_waiting()
    {
  byte[] ram = {0x00, 0x12, 0x18, 0xAB, 0x09};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_0xH0002<=52_R:0xL0004=4");
  trigger.state = RC_TRIGGER_STATE_WAITING;



  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_WAITING);
  ram[2] = (byte)(16);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_WAITING);


  ASSERT_FALSE(trigger.has_hits);


  ram[4] = (byte)(4);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  trigger.state = RC_TRIGGER_STATE_WAITING;
  ram[4] = (byte)(9);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_WAITING);
  ASSERT_FALSE(trigger.has_hits);


  ram[1] = (byte)(5);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);
  _assert_hit_count(trigger, 0, 0, 0U);
  _assert_hit_count(trigger, 0, 1, 1U);
    }

    public static void test_evaluate_trigger_reset()
    {
  byte[] ram = {0x00, 0x05, 0x10, 0xAB, 0x09};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_0xH0002<=52_R:0xL0004=4");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[4] = (byte)(4);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_FALSE(trigger.has_hits);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_FALSE(trigger.has_hits);
    }

    public static void test_evaluate_trigger_reset_next()
    {
  byte[] ram = {0x00, 0x05, 0x10, 0xAB, 0x09};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "Z:0xL0004=4_0xH0001=5.2._0xH0003=3");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[4] = (byte)(4);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[3] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[4] = (byte)(5);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[4] = (byte)(4);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ram[4] = (byte)(5);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
    }

    public static void test_evaluate_trigger_triggered()
    {
  byte[] ram = {0x00, 0x05, 0x10, 0xAB, 0x09};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_0xH0002<=52_R:0xL0004=4");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ram[1] = (byte)(18);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 0, 1, 1U);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 0, 1, 1U);


  ram[1] = (byte)(5);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  _assert_hit_count(trigger, 0, 0, 1U);
  _assert_hit_count(trigger, 0, 1, 1U);


  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.value.memref.value.value, 18U);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.value.memref.value.changed, 1U);
    }

    public static void test_evaluate_trigger_paused()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=18_0xH0003=171_P:0xH0002=1SR:0xH0004=4");


  trigger.state = RC_TRIGGER_STATE_INACTIVE;
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);


  ram[2] = (byte)(2);
  trigger.state = RC_TRIGGER_STATE_WAITING;
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_WAITING);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PAUSED);
  ASSERT_TRUE(trigger.has_hits);
  _assert_hit_count(trigger, 0, 0, 0U);


  ram[2] = (byte)(2);
  ram[3] = (byte)(99);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  ASSERT_TRUE(trigger.has_hits);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PAUSED);
  ASSERT_TRUE(trigger.has_hits);
  _assert_hit_count(trigger, 0, 0, 1U);


  ram[4] = (byte)(4);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PAUSED);
  ASSERT_FALSE(trigger.has_hits);
  _assert_hit_count(trigger, 0, 0, 0U);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PAUSED);


  ram[4] = (byte)(0);
  ram[3] = (byte)(171);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PAUSED);


  ram[2] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_TRIGGERED);
    }

    public static void test_evaluate_trigger_primed()
    {
  byte[] ram = {0x00, 0x01, 0x00, 0x01, 0x00};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0000=1_T:0xH0001=1_0xH0002=1_T:0xH0003=1_0xH0004=1");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[0] = (byte)(ram[2] = 1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[1] = (byte)(0); ram[4] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[0] = (byte)(ram[1] = 1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);


  ram[3] = (byte)(0);
  trigger.state = RC_TRIGGER_STATE_ACTIVE;
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[3] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
    }

    public static void test_evaluate_trigger_primed_in_alts()
    {
  byte[] ram = {0x01, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0000=1ST:0xH0001=1_0xH0002=1ST:0xH0003=1_0xH0004=1");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(ram[4] = 1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[4] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[2] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(ram[4] = 1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[3] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
    }

    public static void test_evaluate_trigger_primed_one_alt()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0000=1ST:0xH0001=1S0xH0002=1");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[2] = (byte)(0); ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);


  ram[1] = (byte)(0); ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);


  ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_TRIGGERED);
    }

    public static void test_evaluate_trigger_disabled()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0000=1ST:0xH0001=1S0xH0002=1");
  trigger.state = RC_TRIGGER_STATE_DISABLED;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_INACTIVE);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_DISABLED);
    }

    public static void test_evaluate_trigger_chained_resetnextif()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "O:0xH0001=1_Z:0xH0002=1_Z:0xH0003=1.2._0xH0004=1.1._T:0xH0000=1");
  trigger.state = RC_TRIGGER_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_ACTIVE);
  _assert_hit_count(trigger, 0, 0, 0);
  _assert_hit_count(trigger, 0, 1, 0);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 0, 3, 0);
  _assert_hit_count(trigger, 0, 4, 0);


  ram[4] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 0, 3, 1);


  ram[3] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 0, 2, 1);
  _assert_hit_count(trigger, 0, 3, 1);


  ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 0);
  _assert_hit_count(trigger, 0, 3, 1);


  ram[1] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_PRIMED);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 1);
  _assert_hit_count(trigger, 0, 3, 1);


  ASSERT_NUM_EQUALS(evaluate_trigger(trigger, memory), RC_TRIGGER_STATE_RESET);
  ASSERT_NUM_EQUALS(trigger.state, RC_TRIGGER_STATE_ACTIVE);
  _assert_hit_count(trigger, 0, 0, 1);
  _assert_hit_count(trigger, 0, 1, 1);
  _assert_hit_count(trigger, 0, 2, 2);
  _assert_hit_count(trigger, 0, 3, 0);
    }

    public static void test_prev_prior_share_memref()
    {
  rc_trigger_t trigger = null;
  rc_memrefs_t memrefs = null;
  char[] buffer = new char[512];

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001=d0xH0001_0xH0001!=p0xH0001");

  memrefs = rc_trigger_get_memrefs(trigger);
  ASSERT_PTR_NOT_NULL(memrefs);
  ASSERT_NUM_EQUALS(memrefs.memrefs.Count, 1);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].address, 1U);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].value.size, RC_MEMSIZE_8_BITS);

  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand2.type, RC_OPERAND_DELTA);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand2.type, RC_OPERAND_PRIOR);
    }

    public static void test_bit_lookups_share_memref()
    {
  rc_trigger_t trigger = null;
  rc_memrefs_t memrefs = null;
  char[] buffer = new char[512];

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xM0001=1_0xN0x0001=0_0xO0x0001=1");

  memrefs = rc_trigger_get_memrefs(trigger);
  ASSERT_PTR_NOT_NULL(memrefs);
  ASSERT_NUM_EQUALS(memrefs.memrefs.Count, 1);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].address, 1U);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].value.size, RC_MEMSIZE_8_BITS);

  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.size, RC_MEMSIZE_BIT_0);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.size, RC_MEMSIZE_BIT_1);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 2).operand1.size, RC_MEMSIZE_BIT_2);
    }

    public static void test_bitcount_shares_memref()
    {
  rc_trigger_t trigger = null;
  rc_memrefs_t memrefs = null;
  char[] buffer = new char[512];

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0001>5_0xK0001!=3");

  memrefs = rc_trigger_get_memrefs(trigger);
  ASSERT_PTR_NOT_NULL(memrefs);
  ASSERT_NUM_EQUALS(memrefs.memrefs.Count, 1);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].address, 1U);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].value.size, RC_MEMSIZE_8_BITS);

  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 0).operand1.size, RC_MEMSIZE_8_BITS);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.type, RC_OPERAND_ADDRESS);
  ASSERT_NUM_EQUALS(trigger_get_cond(trigger, 0, 1).operand1.size, RC_MEMSIZE_BITCOUNT);
    }

    public static void test_large_memref_not_shared()
    {
  rc_trigger_t trigger = null;
  rc_memrefs_t memrefs = null;
  char[] buffer = new char[512];

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH1234=1_0xX1234>d0xX1234");

  memrefs = rc_trigger_get_memrefs(trigger);
  ASSERT_PTR_NOT_NULL(memrefs);


  ASSERT_NUM_EQUALS(memrefs.memrefs.Count, 2);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].address, 0x1234U);
  ASSERT_NUM_EQUALS(memrefs.memrefs[0].value.size, RC_MEMSIZE_8_BITS);

  ASSERT_NUM_EQUALS(memrefs.memrefs[1].address, 0x1234U);
  ASSERT_NUM_EQUALS(memrefs.memrefs[1].value.size, RC_MEMSIZE_32_BITS);
    }

    public static void test_remember_recall()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:1_{recall}=1(3)");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 1, 3U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 1, 3U);
    }

    public static void test_remember_recall_separate_accumulator_per_group()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:1_{recall}=1.3.S{recall}=1.3.SK:1_K:{recall}*2_{recall}=2.5.");




  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 2, 1U);




  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 2, 2U);




  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 3U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 2, 3U);




  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 3U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 2, 4U);





  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 1, 3U);
  _assert_hit_count(trigger, 1, 0, 0U);
  _assert_hit_count(trigger, 2, 2, 5U);
    }

    public static void test_remember_recall_separate_accumulator_per_group_complex()
    {
  byte[] ram = new byte[128];
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1280];

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  Array.Clear(ram);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0=0SK:0x 0002&1023_K:{recall}*2_K:{recall}+4_{recall}=100SK:0x 0004&1023_K:{recall}*2_K:{recall}+4_{recall}=100");



  _assert_evaluate_trigger(trigger, memory, 0);



  ram[2] = (byte)(0x30);
  _assert_evaluate_trigger(trigger, memory, 1);



  ram[2] = (byte)(0x00);
  ram[4] = (byte)(0x30);
  _assert_evaluate_trigger(trigger, memory, 1);



  ram[4] = (byte)(0x00);
  _assert_evaluate_trigger(trigger, memory, 0);
    }

    public static void test_remember_recall_use_same_value_multiple()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  ram[0] = (byte)(1);
  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:5_A:0xH00_C:{recall}=6_B:0xH00_C:{recall}=4_M:0=1.4.");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 2, 1U);
  _assert_hit_count(trigger, 0, 4, 1U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 4U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 2, 2U);
  _assert_hit_count(trigger, 0, 4, 2U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 4U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 4U);


  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 2, 3U);
  _assert_hit_count(trigger, 0, 4, 3U);
  ASSERT_NUM_EQUALS(trigger.measured_value, 6U);
  ASSERT_NUM_EQUALS(trigger.measured_target, 4U);
    }

    public static void test_remember_recall_in_pause_and_main()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:0xH00_{recall}<3.4._K:0xH00*2_{recall}>0xH01_K:0xH00*2_P:{recall}=2");


  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);

  ram[0] = (byte)(1);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1U);

  ram[0] = (byte)(2);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);

  ram[0] = (byte)(3);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 2U);

  ram[0] = (byte)(0);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 3U);

  ram[0] = (byte)(1);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 3U);

  ram[0] = (byte)(2);

  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 4U);

  ram[0] = (byte)(10);

  _assert_evaluate_trigger(trigger, memory, 1);
  _assert_hit_count(trigger, 0, 1, 4U);
    }

    public static void test_remember_recall_in_pause_with_chain()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  rc_condition_t condition = null;
  char[] buffer = new char[640];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "I:{recall}_I:0xH02_0xH03=10_K:0xH00_P:0=1");


  condition = trigger.requirement.conditions;
  ASSERT_NUM_EQUALS(condition.operand1.type, RC_OPERAND_RECALL);
  ASSERT_PTR_NOT_NULL(condition.operand1.value.memref);

  condition = condition.next;
  ASSERT_NUM_EQUALS(condition.operand1.value.memref.value.memref_type, RC_MEMREF_TYPE_MODIFIED_MEMREF);
  ASSERT_NUM_EQUALS(((rc_modified_memref_t)condition.operand1.value.memref).parent.type, RC_OPERAND_RECALL);
  ASSERT_PTR_NOT_NULL(((rc_modified_memref_t)condition.operand1.value.memref).parent.value.memref);


  _assert_evaluate_trigger(trigger, memory, 0);

  ram[2] = (byte)(1);

  _assert_evaluate_trigger(trigger, memory, 0);

  ram[4] = (byte)(10);

  _assert_evaluate_trigger(trigger, memory, 1);
    }

    public static void test_remember_recall_in_addaddress()
    {
  byte[] ram = { 0x02, 0x03, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:0xH0000-1_K:{recall}*2_I:{recall}+0xH0001_0xH0000=60");


  _assert_evaluate_trigger(trigger, memory, 0);


  ram[5] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[0] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[7] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[1] = (byte)(0);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[4] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 1);
    }

    public static void test_remember_recall_self_in_addaddress()
    {
  byte[] ram = { 0x02, 0x03, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:0xH0000_K:{recall}_I:{recall}_0xH0001=60");


  _assert_evaluate_trigger(trigger, memory, 0);


  ram[3] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[0] = (byte)(3);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[4] = (byte)(60);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[0] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[3] = (byte)(9);
  _assert_evaluate_trigger(trigger, memory, 0);
    }

    public static void test_remember_in_main_recall_in_pause()
    {
  byte[] ram = { 0x02, 0x03, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "K:0xH0000&15_1=1.6._N:{recall}!=2_P:0xH0001=1");





  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1);




  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);
  _assert_hit_count(trigger, 0, 1, 1);
    }

    public static void test_trailing_andnext()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0002=1_N:0xH0001=1");
  ASSERT_PTR_NOT_NULL(trigger.requirement.conditions);
  ASSERT_PTR_NOT_NULL(trigger.requirement.conditions.next);
  ASSERT_PTR_NULL(trigger.requirement.conditions.next.next);


  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
    }

    public static void test_trailing_andnext_with_alt()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_trigger_t trigger = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_trigger(ref trigger, buffer, buffer.Length, "0xH0002=1_N:0xH0001=1SR:0xH0003=1");
  ASSERT_PTR_NOT_NULL(trigger.requirement.conditions);
  ASSERT_PTR_NOT_NULL(trigger.requirement.conditions.next);
  ASSERT_PTR_NULL(trigger.requirement.conditions.next.next);
  ASSERT_PTR_NOT_NULL(trigger.alternative.conditions);
  ASSERT_PTR_NULL(trigger.alternative.conditions.next);


  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[1] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);


  ram[2] = (byte)(1);
  _assert_evaluate_trigger(trigger, memory, 1);


  ram[2] = (byte)(2);
  _assert_evaluate_trigger(trigger, memory, 0);
    }

    public static void test_trigger()
    {
  


  TEST("test_alt_groups", () => test_alt_groups());
  TEST("test_empty_core", () => test_empty_core());
  TEST("test_empty_alt", () => test_empty_alt());
  TEST("test_empty_last_alt", () => test_empty_last_alt());
  TEST("test_empty_all_alts", () => test_empty_all_alts());


  TEST("test_resetif_in_alt_group", () => test_resetif_in_alt_group());


  TEST("test_pauseif_in_alt_group", () => test_pauseif_in_alt_group());
  TEST("test_pauseif_resetif_in_alt_group", () => test_pauseif_resetif_in_alt_group());
  TEST("test_pauseif_hitcount_with_reset", () => test_pauseif_hitcount_with_reset());


  TEST("test_measured", () => test_measured());
  TEST("test_measured_as_percent", () => test_measured_as_percent());
  TEST("test_measured_comparison", () => test_measured_comparison());
  TEST("test_measured_addhits", () => test_measured_addhits());
  TEST("test_measured_indirect", () => test_measured_indirect());
  TEST("test_measured_multiple", () => test_measured_multiple());
  TEST("test_measured_multiple_with_hitcount_in_core", () => test_measured_multiple_with_hitcount_in_core());
  TEST("test_measured_while_paused", () => test_measured_while_paused());
  TEST("test_measured_while_paused_multiple", () => test_measured_while_paused_multiple());
  TEST("test_measured_while_paused_reset_alt", () => test_measured_while_paused_reset_alt());
  TEST("test_measured_while_paused_reset_core", () => test_measured_while_paused_reset_core());
  TEST("test_measured_while_paused_reset_non_hitcount", () => test_measured_while_paused_reset_non_hitcount());
  TEST("test_measured_while_paused_extra_alts", () => test_measured_while_paused_extra_alts());
  TEST("test_measured_reset_hitcount", () => test_measured_reset_hitcount());
  TEST("test_measured_reset_comparison", () => test_measured_reset_comparison());
  TEST("test_measured_if", () => test_measured_if());
  TEST("test_measured_if_comparison", () => test_measured_if_comparison());
  TEST("test_measured_if_multiple_measured", () => test_measured_if_multiple_measured());
  TEST("test_measured_if_multiple_measured_if", () => test_measured_if_multiple_measured_if());
  TEST("test_measured_if_while_paused", () => test_measured_if_while_paused());
  TEST("test_measured_trigger", () => test_measured_trigger());


  TEST("test_resetnextif_trigger", () => test_resetnextif_trigger());


  TEST("test_evaluate_trigger_inactive", () => test_evaluate_trigger_inactive());
  TEST("test_evaluate_trigger_waiting", () => test_evaluate_trigger_waiting());
  TEST("test_evaluate_trigger_reset", () => test_evaluate_trigger_reset());
  TEST("test_evaluate_trigger_reset_next", () => test_evaluate_trigger_reset_next());
  TEST("test_evaluate_trigger_triggered", () => test_evaluate_trigger_triggered());
  TEST("test_evaluate_trigger_paused", () => test_evaluate_trigger_paused());
  TEST("test_evaluate_trigger_primed", () => test_evaluate_trigger_primed());
  TEST("test_evaluate_trigger_primed_in_alts", () => test_evaluate_trigger_primed_in_alts());
  TEST("test_evaluate_trigger_primed_one_alt", () => test_evaluate_trigger_primed_one_alt());
  TEST("test_evaluate_trigger_disabled", () => test_evaluate_trigger_disabled());
  TEST("test_evaluate_trigger_chained_resetnextif", () => test_evaluate_trigger_chained_resetnextif());


  TEST("test_prev_prior_share_memref", () => test_prev_prior_share_memref());
  TEST("test_bit_lookups_share_memref", () => test_bit_lookups_share_memref());
  TEST("test_bitcount_shares_memref", () => test_bitcount_shares_memref());
  TEST("test_large_memref_not_shared", () => test_large_memref_not_shared());


  TEST("test_remember_recall", () => test_remember_recall());
  TEST("test_remember_recall_separate_accumulator_per_group", () => test_remember_recall_separate_accumulator_per_group());
  TEST("test_remember_recall_separate_accumulator_per_group_complex", () => test_remember_recall_separate_accumulator_per_group_complex());
  TEST("test_remember_recall_use_same_value_multiple", () => test_remember_recall_use_same_value_multiple());
  TEST("test_remember_recall_in_pause_and_main", () => test_remember_recall_in_pause_and_main());
  TEST("test_remember_recall_in_pause_with_chain", () => test_remember_recall_in_pause_with_chain());
  TEST("test_remember_recall_in_addaddress", () => test_remember_recall_in_addaddress());
  TEST("test_remember_recall_self_in_addaddress", () => test_remember_recall_self_in_addaddress());
  TEST("test_remember_in_main_recall_in_pause", () => test_remember_in_main_recall_in_pause());


  TEST("test_trailing_andnext", () => test_trailing_andnext());
  TEST("test_trailing_andnext_with_alt", () => test_trailing_andnext_with_alt());
    }

}
