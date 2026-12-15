// Translated from rcheevos test_rc_runtime.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_runtime
{
    static rc_runtime_event_t[] events = new rc_runtime_event_t[16];
    static int event_count = 0;
    static rc_runtime_t discarding_event_handler_runtime = null;
    static void event_handler(in rc_runtime_event_t e)
    {
  events[event_count++] = e;
    }

    static void _assert_event(byte type, uint id, int value)
    {
  int i = default;

  for (i = 0; i < event_count; ++i) {
    if (events[i].id == id && events[i].type == type && events[i].value == value)
      return;
  }

  ASSERT_FAIL("expected event not found");
    }

    static void _assert_activate_achievement(rc_runtime_t runtime, uint id, string memaddr)
    {
  int result = rc_runtime_activate_achievement(runtime, id, memaddr);
  ASSERT_NUM_EQUALS(result, RC_OK);
    }

    static void _assert_activate_lboard(rc_runtime_t runtime, uint id, string memaddr)
    {
  int result = rc_runtime_activate_lboard(runtime, id, memaddr);
  ASSERT_NUM_EQUALS(result, RC_OK);
    }

    static void _assert_activate_richpresence(rc_runtime_t runtime, string script)
    {
  int result = rc_runtime_activate_richpresence(runtime, script);
  ASSERT_NUM_EQUALS(result, RC_OK);
    }

    static void assert_do_frame(rc_runtime_t runtime, memory_t memory)
    {
  event_count = 0;
  rc_runtime_do_frame(runtime, event_handler, read_memory, memory, null);
    }

    static void _assert_richpresence_display_string(rc_runtime_t runtime, memory_t memory, string expected)
    {
  char[] buffer = new char[512];
  int expected_len = (int)strlen(expected);
  int result = rc_runtime_get_richpresence(runtime, buffer, buffer.Length, read_memory, memory, null);
  ASSERT_STR_EQUALS(buffer, expected);
  ASSERT_NUM_EQUALS(result, expected_len);
    }

    public static void test_two_achievements_activate_and_trigger()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0002=10");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 2, 0);


  ram[1] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  rc_reset_trigger(runtime.triggers[1].trigger);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_deactivate_achievements()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0002=10");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  rc_runtime_deactivate_achievement(runtime, 1);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);


  ram[1] = (byte)(ram[2] = 10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 2, 0);


  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  ASSERT_NUM_EQUALS(runtime.trigger_count, 2);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_achievement_measured()
    {

  byte[] ram = { 0, 10, 10, 0xDB, 0x0F, 0x49, 0x41 };
  char[] buffer = new char[32];
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();
  uint value = default;
  uint target = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "0xH0002==10");
  _assert_activate_achievement(runtime, 2, "M:0xH0002==10");
  _assert_activate_achievement(runtime, 3, "G:0xH0002==10");
  _assert_activate_achievement(runtime, 4, "M:fF0003==f12.56637");


  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 1, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 1, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "0/10");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "0%");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 4, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 12);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 4, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "0/12");
  ASSERT_FALSE(rc_runtime_get_achievement_measured(runtime, 5, ref value, ref target));
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 5, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");


  ram[2] = (byte)(9);
  ram[6] = (byte)(0x40);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 1, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 1, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 9);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "9/10");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 9);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "90%");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 4, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 3);
  ASSERT_NUM_EQUALS(target, 12);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 4, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "3/12");


  ram[2] = (byte)(12);
  ram[6] = (byte)(0x42);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 1, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 1, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 12);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "10/10");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 12);
  ASSERT_NUM_EQUALS(target, 10);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "100%");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 4, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 50);
  ASSERT_NUM_EQUALS(target, 12);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 4, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "12/12");


  ram[2] = (byte)(10);
  ram[6] = (byte)(0x41);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 1, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 1, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 4, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 4, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");

  rc_runtime_destroy(runtime);
    }

    public static void test_achievement_measured_maxint()
    {
  byte[] ram = { 0xFF, 0xFF, 0xFF, 0xFF };
  char[] buffer = new char[32];
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();
  uint value = default;
  uint target = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 2, "M:0xX0000==hFFFFFFFF");
  _assert_activate_achievement(runtime, 3, "G:0xX0000==hFFFFFFFF");


  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "0/4294967295");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "0%");


  ram[1] = (byte)(ram[3] = 0x7F);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0x7FFF7FFF);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "2147450879/4294967295");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0x7FFF7FFF);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "49%");


  ram[1] = (byte)(ram[3] = 0xFE);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0xFEFFFEFF);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "4278189823/4294967295");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0xFEFFFEFF);
  ASSERT_NUM_EQUALS(target, 0xFFFFFFFF);
  ASSERT_TRUE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "99%");


  ram[1] = (byte)(ram[3] = 0xFF);
  assert_do_frame(runtime, memory);
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 2, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 2, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");
  ASSERT_TRUE(rc_runtime_get_achievement_measured(runtime, 3, ref value, ref target));
  ASSERT_NUM_EQUALS(value, 0);
  ASSERT_NUM_EQUALS(target, 0);
  ASSERT_FALSE(rc_runtime_format_achievement_measured(runtime, 3, buffer, buffer.Length));
  ASSERT_STR_EQUALS(buffer, "");

  rc_runtime_destroy(runtime);
    }

    public static void test_two_achievements_differing_resets_in_alts()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10S1=1SR:0xH0000!=0");
  _assert_activate_achievement(runtime, 2, "0xH0001=10S1=1SR:0xH0000!=1");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);


  ram[1] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[1] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  ram[0] = (byte)(1);
  rc_reset_trigger(runtime.triggers[0].trigger);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 2, 0);


  ram[0] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_shared_memref()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();
  rc_memref_t memref1 = null;
  rc_memref_t memref2 = null;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0001=12");

  memref1 = runtime.triggers[0].trigger.requirement.conditions.operand1.value.memref;
  memref2 = runtime.triggers[1].trigger.requirement.conditions.operand1.value.memref;
  ASSERT_PTR_EQUALS(memref1, memref2);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);


  rc_runtime_deactivate_achievement(runtime, 2);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_PTR_NOT_NULL(runtime.triggers[0].trigger);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);


  ram[1] = (byte)(12);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[1] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  _assert_activate_achievement(runtime, 2, "0xH0001=12");
  ASSERT_NUM_EQUALS(runtime.trigger_count, 2);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 2, 0);


  rc_runtime_deactivate_achievement(runtime, 1);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);


  ram[1] = (byte)(12);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 2, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_replace_active_trigger()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 1, "0xH0002=10");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[1] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);

  rc_runtime_destroy(runtime);
    }

    static void discarding_event_handler(in rc_runtime_event_t e)
    {
    event_handler(e);
    rc_runtime_deactivate_achievement(discarding_event_handler_runtime, e.id);
    }

    public static void test_trigger_deactivation()
    {
  byte[] ram = { 0, 9, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "0xH0001=10_d0xH0001=9");
  _assert_activate_achievement(runtime, 2, "0xH0001=10_d0xH0001=9");
  _assert_activate_achievement(runtime, 3, "0xH0001=10_d0xH0001=9");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 3);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.triggers[2].trigger.state, RC_TRIGGER_STATE_ACTIVE);


  ram[1] = (byte)(10);
  event_count = 0;
  discarding_event_handler_runtime = runtime;
  rc_runtime_do_frame(runtime, discarding_event_handler, read_memory, memory, null);
  discarding_event_handler_runtime = null;

  ASSERT_NUM_EQUALS(event_count, 3);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 2, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 3, 0);


  ASSERT_NUM_EQUALS(runtime.trigger_count, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_trigger_with_resetif()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "R:0xH0003=1_0xH0004=1.1._T:0xH0000=1");
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[4] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[3] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_RESET, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);


  ram[3] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_trigger_with_resetnextif()
    {
  byte[] ram = {0x00, 0x00, 0x00, 0x00, 0x00};
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "O:0xH0001=1_Z:0xH0002=1_Z:0xH0003=1.2._0xH0004=1.1._T:0xH0000=1");
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.trigger_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[4] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[3] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_RESET, 1, 0);


  ram[1] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_PRIMED);
  ASSERT_NUM_EQUALS(event_count, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_RESET, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_reset_event()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();
  rc_condition_t cond = null;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10.2._R:0xH0002=10");
  cond = runtime.triggers[0].trigger.requirement.conditions;


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[2] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 1);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_RESET, 1, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[2] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 1);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 2);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);
  ASSERT_NUM_EQUALS(cond.current_hits, 2);

  rc_runtime_destroy(runtime);
    }

    public static void test_paused_event()
    {
  byte[] ram = { 0, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_achievement(runtime, 1, "0xH0001=10.2._P:0xH0002=10");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PAUSED, 1, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[2] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PAUSED, 1, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[2] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_primed_event()
    {
  byte[] ram = { 0, 1, 0, 1, 0, 0 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "0xH0000=1_T:0xH0001=1_0xH0002=1_T:0xH0003=1_P:0xH0004=1_R:0xH0005=1");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_ACTIVATED, 1, 0);


  ram[1] = (byte)(ram[3] = 0);
  ram[0] = (byte)(ram[2] = 1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[0] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);


  ram[0] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[4] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PAUSED, 1, 0);


  ram[4] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[5] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_RESET, 1, 0);


  ram[5] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PRIMED, 1, 0);


  ram[1] = (byte)(ram[3] = 1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_UNPRIMED, 1, 0);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_progress_event()
    {
  byte[] ram = { 0, 1 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "M:0xH0001>=10");
  runtime.triggers[0].trigger.state = RC_TRIGGER_STATE_ACTIVE;


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(2);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 2);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(0);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 0);


  ram[1] = (byte)(9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 9);


  ram[1] = (byte)(10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  ram[1] = (byte)(11);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_progress_event_as_percent()
    {
  byte[] ram = { 0, 1 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_achievement(runtime, 1, "G:0xH0001>=200");
  runtime.triggers[0].trigger.state = RC_TRIGGER_STATE_ACTIVE;


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(2);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 1);


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(3);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(4);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 2);


  ram[1] = (byte)(1);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 0);


  ram[1] = (byte)(199);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED, 1, 99);


  ram[1] = (byte)(200);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED, 1, 0);


  ram[1] = (byte)(40);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(event_count, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_lboard()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_lboard(runtime, 1, "STA:0xH0001=10::SUB:0xH0001=11::CAN:0xH0001=12::VAL:0xH0000");
  _assert_activate_lboard(runtime, 2, "STA:0xH0002=10::SUB:0xH0002=11::CAN:0xH0002=12::VAL:0xH0000*2");


  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_STARTED, 1, 2);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_STARTED, 2, 4);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[0] = (byte)(3);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_UPDATED, 1, 3);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_UPDATED, 2, 6);


  ram[0] = (byte)(4);
  ram[1] = (byte)(11);
  ram[2] = (byte)(12);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_TRIGGERED, 1, 4);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_CANCELED, 2, 0);


  ram[1] = (byte)(ram[2] = 10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 9);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(event_count, 0);


  ram[1] = (byte)(ram[2] = 10);
  assert_do_frame(runtime, memory);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(event_count, 2);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_STARTED, 1, 4);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_STARTED, 2, 8);

  rc_runtime_destroy(runtime);
    }

    static void test_format_lboard_value(int format, int value, string expected)
    {
  char[] buffer = new char[64];
  int result = default;

  result = rc_runtime_format_lboard_value(buffer, buffer.Length, value, format);
  ASSERT_STR_EQUALS(buffer, expected);
  ASSERT_NUM_EQUALS(result, strlen(expected));
    }

    public static void test_richpresence()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_richpresence_display_string(runtime, memory, "");


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\nScore is @Points(0x 0001) Points");
  _assert_richpresence_display_string(runtime, memory, "Score is 0 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,570 Points");


  ram[1] = (byte)(20);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,570 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,580 Points");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_starts_with_macro()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001) Points");
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570 Points");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_macro_only()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001)");
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_conditional()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n?0xH0000=2?@Points(0x 0001) points\nScore is @Points(0x 0001) Points");
  _assert_richpresence_display_string(runtime, memory, "Score is 0 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570 points");


  ram[0] = (byte)(0);
  ram[1] = (byte)(20);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,580 Points");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_conditional_with_hits()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n?0xH0000=1.2.?Score is @Points(0x 0001) Points\n@Points(0x 0001) points");
  _assert_richpresence_display_string(runtime, memory, "0 points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570 points");


  ram[0] = (byte)(1);
  ram[1] = (byte)(20);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,580 points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,580 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,580 Points");


  rc_runtime_reset(runtime);
  ram[0] = (byte)(2);
  ram[1] = (byte)(30);
  assert_do_frame(runtime, memory);

  ram[0] = (byte)(1);
  assert_do_frame(runtime, memory);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 2,590 Points");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_conditional_with_hits_after_match()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n?0xH0002=10?It's @Points(0x 0001)\n?0xH0000=1.2.?Score is @Points(0x 0001) Points\n@Points(0x 0001) points");
  _assert_richpresence_display_string(runtime, memory, "0 points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "It's 2,570");


  ram[0] = (byte)(1);
  ram[1] = (byte)(20);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "It's 2,580");


  ram[2] = (byte)(20);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 5,140 Points");


  rc_runtime_reset(runtime);
  ram[0] = (byte)(2);
  ram[1] = (byte)(10);
  ram[2] = (byte)(10);
  assert_do_frame(runtime, memory);

  ram[0] = (byte)(1);
  ram[1] = (byte)(20);
  assert_do_frame(runtime, memory);
  ram[2] = (byte)(20);
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Score is 5,140 Points");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_reload()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001) Points");
  _assert_richpresence_display_string(runtime, memory, "0 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570 Points");


  ram[1] = (byte)(20);
  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001) Bananas");
  _assert_richpresence_display_string(runtime, memory, "2,570 Bananas");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,580 Bananas");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_reload_addaddress()
    {

  byte[] ram = { 1, 10, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(I:0xH0000_M:0x 0001) Points");
  _assert_richpresence_display_string(runtime, memory, "0 Points");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,570 Points");



  ram[2] = (byte)(20);
  _assert_activate_richpresence(runtime, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(I:0xH0000_M:0x 0001) Bananas");
  _assert_richpresence_display_string(runtime, memory, "2,570 Bananas");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "2,580 Bananas");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_static()
    {
  byte[] ram = { 2, 10, 10 };
  memory_t memory = new memory_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);

  _assert_activate_richpresence(runtime, "Display:\nHello, world!");
  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Hello, world!");


  assert_do_frame(runtime, memory);
  _assert_richpresence_display_string(runtime, memory, "Hello, world!");

  rc_runtime_destroy(runtime);
    }

    public static void test_richpresence_addsource_chain()
    {
  rc_runtime_t runtime = new rc_runtime_t();
  rc_runtime_init(runtime);


  _assert_activate_richpresence(runtime, "Display:\n" +
    "@Number(0xH0000_0xH0001_0xH0002_0xH0003_0xH0004_0xH0005_0xH0006_0xH0007_" +
            "0xH0010_0xH0011_0xH0012_0xH0013_0xH0014_0xH0015_0xH0016_0xH0017_" +
            "0xH0020_0xH0021_0xH0022_0xH0023_0xH0024_0xH0025_0xH0026_0xH0027_" +
            "0xH0030_0xH0031_0xH0032_0xH0033_0xH0034_0xH0035_0xH0036_0xH0037_" +
            "0xH0040_0xH0041_0xH0042_0xH0043)\n");

  rc_runtime_destroy(runtime);
    }

    sealed class memory_invalid_t
    {
        public memory_t memory = new memory_t();
        public rc_runtime_t runtime;
        public uint invalid_address;
    }

    static uint read_memory_invalid(uint address, Span<byte> buffer, uint num_bytes, object ud)
    {
  memory_invalid_t memory = (memory_invalid_t)ud;
  if (memory.invalid_address != address)
    return read_memory(address, buffer, num_bytes, memory.memory);

  rc_runtime_invalidate_address(memory.runtime, address);
  return 0;
    }

    static void assert_do_frame_invalid(rc_runtime_t runtime, memory_invalid_t memory, uint invalid_address)
    {
  event_count = 0;
  memory.runtime = runtime;
  memory.invalid_address = invalid_address;
  rc_runtime_do_frame(runtime, event_handler, read_memory_invalid, memory, null);
    }

    public static void test_invalidate_address()
    {
  byte[] ram = { 0, 10, 10 };
  memory_invalid_t memory = new memory_invalid_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.memory.ram = ram;
  memory.memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);
  event_count = 0;

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0002=10");


  assert_do_frame_invalid(runtime, memory, 0);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);


  assert_do_frame_invalid(runtime, memory, 3);
  ASSERT_NUM_EQUALS(event_count, 0);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);


  assert_do_frame_invalid(runtime, memory, 2);
  ASSERT_NUM_EQUALS(event_count, 1);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_DISABLED);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 2, 2);


  assert_do_frame_invalid(runtime, memory, 2);
  ASSERT_NUM_EQUALS(event_count, 0);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_DISABLED);

  rc_runtime_destroy(runtime);
    }

    public static void test_invalidate_address_no_memrefs()
    {
  rc_runtime_t runtime = new rc_runtime_t();
  rc_runtime_init(runtime);


  rc_runtime_invalidate_address(runtime, 0);

  rc_runtime_destroy(runtime);
    }

    public static void test_invalidate_address_shared_memref()
    {
  byte[] ram = { 0, 10, 10 };
  memory_invalid_t memory = new memory_invalid_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.memory.ram = ram;
  memory.memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);
  event_count = 0;

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0002=10");
  _assert_activate_achievement(runtime, 3, "0xH0001=10S0xH0002=10S0xH0003=10");


  assert_do_frame_invalid(runtime, memory, 0);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[2].trigger.state, RC_TRIGGER_STATE_WAITING);


  assert_do_frame_invalid(runtime, memory, 2);
  ASSERT_NUM_EQUALS(event_count, 2);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_DISABLED);
  ASSERT_NUM_EQUALS(runtime.triggers[2].trigger.state, RC_TRIGGER_STATE_DISABLED);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 2, 2);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 3, 2);

  rc_runtime_destroy(runtime);
    }

    public static void test_invalidate_address_leaderboard()
    {
  byte[] ram = { 0, 10, 10 };
  memory_invalid_t memory = new memory_invalid_t();
  rc_runtime_t runtime = new rc_runtime_t();

  memory.memory.ram = ram;
  memory.memory.size = (int)(ram.Length);

  rc_runtime_init(runtime);
  event_count = 0;

  _assert_activate_lboard(runtime, 1, "STA:0xH0001=10::SUB:0xH0001=11::CAN:0xH0001=12::VAL:0xH0001");
  _assert_activate_lboard(runtime, 2, "STA:0xH0002=10::SUB:0xH0002=11::CAN:0xH0002=12::VAL:0xH0002*2");


  assert_do_frame_invalid(runtime, memory, 0);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(event_count, 0);


  assert_do_frame_invalid(runtime, memory, 2);
  ASSERT_NUM_EQUALS(event_count, 1);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_DISABLED);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_DISABLED, 2, 2);

  rc_runtime_destroy(runtime);
    }

    static int validate_address_handler(uint address)
    {
  return (address & 1) == 0 ? 1 : 0;
    }

    public static void test_validate_addresses()
    {
  rc_runtime_t runtime = new rc_runtime_t();

  rc_runtime_init(runtime);
  event_count = 0;

  _assert_activate_achievement(runtime, 1, "0xH0001=10");
  _assert_activate_achievement(runtime, 2, "0xH0003=10");
  _assert_activate_achievement(runtime, 3, "0xH0002=10");
  _assert_activate_achievement(runtime, 4, "0xH0001=10");
  _assert_activate_lboard(runtime, 1, "STA:0xH0001=10::SUB:0xH0001=11::CAN:0xH0001=12::VAL:0xH0001");
  _assert_activate_lboard(runtime, 2, "STA:0xH0002=10::SUB:0xH0002=11::CAN:0xH0002=12::VAL:0xH0002*2");


  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[2].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[3].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_WAITING);


  rc_runtime_validate_addresses(runtime, event_handler, validate_address_handler);
  ASSERT_NUM_EQUALS(runtime.triggers[0].trigger.state, RC_TRIGGER_STATE_DISABLED);
  ASSERT_NUM_EQUALS(runtime.triggers[1].trigger.state, RC_TRIGGER_STATE_DISABLED);
  ASSERT_NUM_EQUALS(runtime.triggers[2].trigger.state, RC_TRIGGER_STATE_WAITING);
  ASSERT_NUM_EQUALS(runtime.triggers[3].trigger.state, RC_TRIGGER_STATE_DISABLED);
  ASSERT_NUM_EQUALS(runtime.lboards[0].lboard.state, RC_LBOARD_STATE_DISABLED);
  ASSERT_NUM_EQUALS(runtime.lboards[1].lboard.state, RC_LBOARD_STATE_WAITING);

  ASSERT_NUM_EQUALS(event_count, 4);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 1, 1);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 2, 3);
  _assert_event(RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED, 4, 1);
  _assert_event(RC_RUNTIME_EVENT_LBOARD_DISABLED, 1, 1);

  rc_runtime_destroy(runtime);
    }

    public static void test_runtime()
    {
  


  TEST("test_two_achievements_activate_and_trigger", () => test_two_achievements_activate_and_trigger());
  TEST("test_deactivate_achievements", () => test_deactivate_achievements());
  TEST("test_achievement_measured", () => test_achievement_measured());
  TEST("test_achievement_measured_maxint", () => test_achievement_measured_maxint());
  TEST("test_two_achievements_differing_resets_in_alts", () => test_two_achievements_differing_resets_in_alts());

  TEST("test_shared_memref", () => test_shared_memref());
  TEST("test_replace_active_trigger", () => test_replace_active_trigger());
  TEST("test_trigger_deactivation", () => test_trigger_deactivation());
  TEST("test_trigger_with_resetif", () => test_trigger_with_resetif());
  TEST("test_trigger_with_resetnextif", () => test_trigger_with_resetnextif());


  TEST("test_reset_event", () => test_reset_event());
  TEST("test_paused_event", () => test_paused_event());
  TEST("test_primed_event", () => test_primed_event());
  TEST("test_progress_event", () => test_progress_event());
  TEST("test_progress_event_as_percent", () => test_progress_event_as_percent());


  TEST("test_lboard", () => test_lboard());
  TEST("test_format_lboard_value(RC_FORMAT_VALUE, 12345, \"12,345\")", () => test_format_lboard_value(RC_FORMAT_VALUE, 12345, "12,345"));
  TEST("test_format_lboard_value(RC_FORMAT_VALUE, -12345, \"-12,345\")", () => test_format_lboard_value(RC_FORMAT_VALUE, -12345, "-12,345"));
  TEST("test_format_lboard_value(RC_FORMAT_VALUE, unchecked((int)0xFFFFFFFF), \"-1\")", () => test_format_lboard_value(RC_FORMAT_VALUE, unchecked((int)0xFFFFFFFF), "-1"));
  TEST("test_format_lboard_value(RC_FORMAT_SCORE, 12345, \"012345\")", () => test_format_lboard_value(RC_FORMAT_SCORE, 12345, "012345"));
  TEST("test_format_lboard_value(RC_FORMAT_SECONDS, 345, \"5:45\")", () => test_format_lboard_value(RC_FORMAT_SECONDS, 345, "5:45"));
  TEST("test_format_lboard_value(RC_FORMAT_CENTISECS, 12345, \"2:03.45\")", () => test_format_lboard_value(RC_FORMAT_CENTISECS, 12345, "2:03.45"));
  TEST("test_format_lboard_value(RC_FORMAT_FRAMES, 12345, \"3:25.75\")", () => test_format_lboard_value(RC_FORMAT_FRAMES, 12345, "3:25.75"));
  TEST("test_richpresence", () => test_richpresence());
  TEST("test_richpresence_starts_with_macro", () => test_richpresence_starts_with_macro());
  TEST("test_richpresence_macro_only", () => test_richpresence_macro_only());
  TEST("test_richpresence_conditional", () => test_richpresence_conditional());
  TEST("test_richpresence_conditional_with_hits", () => test_richpresence_conditional_with_hits());
  TEST("test_richpresence_conditional_with_hits_after_match", () => test_richpresence_conditional_with_hits_after_match());
  TEST("test_richpresence_reload", () => test_richpresence_reload());
  TEST("test_richpresence_reload_addaddress", () => test_richpresence_reload_addaddress());
  TEST("test_richpresence_static", () => test_richpresence_static());
  TEST("test_richpresence_addsource_chain", () => test_richpresence_addsource_chain());


  TEST("test_invalidate_address", () => test_invalidate_address());
  TEST("test_invalidate_address_no_memrefs", () => test_invalidate_address_no_memrefs());
  TEST("test_invalidate_address_shared_memref", () => test_invalidate_address_shared_memref());
  TEST("test_invalidate_address_leaderboard", () => test_invalidate_address_leaderboard());

  TEST("test_validate_addresses", () => test_validate_addresses());
    }

}
