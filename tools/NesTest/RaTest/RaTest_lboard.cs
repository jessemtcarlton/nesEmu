// Translated from rcheevos test_rc_lboard.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_lboard
{
    static void _assert_parse_lboard(ref rc_lboard_t lboard, object buffer, string memaddr)
    {
  int size = default;

  size = rc_lboard_size(memaddr);
  ASSERT_NUM_GREATER_EQUALS(size, 0);


  lboard = rc_parse_lboard(memaddr);
  ASSERT_PTR_NOT_NULL(lboard);
    }

    static int evaluate_lboard(rc_lboard_t lboard, memory_t memory, ref int value)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  eval_state = rc_init_eval_state(read_memory, memory);

  return rc_evaluate_lboard(lboard, ref value, eval_state);
    }

    public static void test_simple_leaderboard()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02");
  ASSERT_NUM_EQUALS(lboard.state, RC_LBOARD_STATE_WAITING);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x34);

  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x34);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x34);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 0x34);
    }

    public static void test_start_and_cancel_same_frame()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH01=18::SUB:0xH00=3::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[1] = (byte)(0x13);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(0x12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);


  ram[1] = (byte)(0x13);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_INACTIVE);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
    }

    public static void test_start_and_submit_same_frame()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH01=10::SUB:0xH01=18::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 0x34);


  ram[1] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_INACTIVE);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
    }

    public static void test_start_and_submit_same_frame_hitcount()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0=1::SUB:1=1::VAL:M:0xH02=52");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 1);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 1);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[2] = (byte)(55);
  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 0);
    }

    public static void test_start_and_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0_0xH01=0::CAN:0xH01=10::SUB:0xH01=18::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(1);
  ram[1] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
    }

    public static void test_start_or_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:S0xH00=1S0xH01=1::CAN:0xH01=10::SUB:0xH01=18::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(0);
  lboard.state = RC_LBOARD_STATE_ACTIVE;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
    }

    public static void test_start_resets_value()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH01=0::CAN:0xH01=10::SUB:0xH01=18::VAL:M:0xH02!=d0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[1] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);

  ram[2]++;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 2);


  ram[1] = (byte)(10);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[1] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2]++;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);
    }

    public static void test_cancel_or_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:S0xH01=12S0xH02=12::SUB:0xH00=3::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[2] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);


  ram[2] = (byte)(0);
  lboard.state = RC_LBOARD_STATE_ACTIVE;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
    }

    public static void test_submit_and_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH01=10::SUB:0xH01=18_0xH03=18::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(0);
  ram[3] = (byte)(18);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(18);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
    }

    public static void test_submit_or_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH01=10::SUB:S0xH01=12S0xH03=12::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[1] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);


  ram[1] = (byte)(0);
  lboard.state = RC_LBOARD_STATE_ACTIVE;
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);


  ram[3] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
    }

    public static void test_progress()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x56);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 0x34);
    }

    public static void test_value_from_hitcount()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02!=d0xH02");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);

  ram[2] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2] = (byte)(11);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);


  ram[2] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 2);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2] = (byte)(13);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2] = (byte)(11);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);
    }

    public static void test_value_from_addhits()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:C:0xH03=1_M:0xH02=1");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[2] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);


  ram[3] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 3);


  ram[2] = (byte)(12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 4);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 1);
    }

    public static void test_value_from_float()
    {

  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56, 0xDB, 0x0F, 0x49, 0x40};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:fF0005");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 3);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 3);
    }

    public static void test_value_from_float_scaled()
    {

  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56, 0xDB, 0x0F, 0x49, 0x40};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:fF0005*100");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 314);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(0);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 314);
    }

    public static void test_value_from_division()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02/2");
  ASSERT_NUM_EQUALS(lboard.state, RC_LBOARD_STATE_WAITING);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x1a);

  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x1a);


  ram[0] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_CANCELED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_ACTIVE);
  ASSERT_NUM_EQUALS(value, 0);


  ram[0] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x1a);


  ram[0] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_TRIGGERED);
  ASSERT_NUM_EQUALS(value, 0x1a);
    }

    public static void test_maximum_value_from_conditions()
    {
  byte[] ram = {0x00, 0x12, 0x34, 0xAB, 0x56};
  memory_t memory = new memory_t();
  rc_lboard_t lboard = null;
  char[] buffer = new char[1024];
  int value = default;

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_lboard(ref lboard, buffer, "STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:Q:0xH01=1_M:0x 02$Q:0xH01=2_M:0x 03");
  lboard.state = RC_LBOARD_STATE_ACTIVE;


  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);


  ram[1] = (byte)(1);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0xAB34);


  ram[1] = (byte)(2);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x56AB);


  ram[3] = (byte)(0x12);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0x5612);


  ram[1] = (byte)(3);
  ASSERT_NUM_EQUALS(evaluate_lboard(lboard, memory, ref value), RC_LBOARD_STATE_STARTED);
  ASSERT_NUM_EQUALS(value, 0);
    }

    public static void test_measured_value_and_condition()
    {
    rc_lboard_t lboard = null;
    char[] buffer = new char[1024];


    _assert_parse_lboard(ref lboard, buffer, "STA:M:0xH00=0::CAN:M:0xH00=2::SUB:M:0xH00=3::VAL:M:0xH04");
    }

    static void test_unparsable_lboard(string memaddr, int expected_error)
    {
  ASSERT_NUM_EQUALS(rc_lboard_size(memaddr), expected_error);
    }

    public static void test_unparsable_strings()
    {
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::GARBAGE\", RC_INVALID_LBOARD_FIELD)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::GARBAGE", RC_INVALID_LBOARD_FIELD));
  TEST("test_unparsable_lboard(\"CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02\", RC_MISSING_START)", () => test_unparsable_lboard("CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02", RC_MISSING_START));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::SUB:0xH00=3::PRO:0xH04::VAL:0xH02\", RC_MISSING_CANCEL)", () => test_unparsable_lboard("STA:0xH00=0::SUB:0xH00=3::PRO:0xH04::VAL:0xH02", RC_MISSING_CANCEL));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::PRO:0xH04::VAL:0xH02\", RC_MISSING_SUBMIT)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::PRO:0xH04::VAL:0xH02", RC_MISSING_SUBMIT));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04\", RC_MISSING_VALUE)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04", RC_MISSING_VALUE));
  TEST("test_unparsable_lboard(\"STA:::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02\", RC_MISSING_START)", () => test_unparsable_lboard("STA:::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02", RC_MISSING_START));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:::SUB:0xH00=3::VAL:0xH02\", RC_MISSING_CANCEL)", () => test_unparsable_lboard("STA:0xH00=0::CAN:::SUB:0xH00=3::VAL:0xH02", RC_MISSING_CANCEL));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:::VAL:0xH02\", RC_MISSING_SUBMIT)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:::VAL:0xH02", RC_MISSING_SUBMIT));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:\", RC_MISSING_VALUE)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:", RC_MISSING_VALUE));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::STA:0=0\", RC_DUPLICATED_START)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::STA:0=0", RC_DUPLICATED_START));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::CAN:0=0\", RC_DUPLICATED_CANCEL)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::CAN:0=0", RC_DUPLICATED_CANCEL));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::SUB:0=0\", RC_DUPLICATED_SUBMIT)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::SUB:0=0", RC_DUPLICATED_SUBMIT));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::VAL:0\", RC_DUPLICATED_VALUE)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::VAL:0", RC_DUPLICATED_VALUE));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::PRO:0\", RC_DUPLICATED_PROGRESS)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::PRO:0xH04::VAL:0xH02::PRO:0", RC_DUPLICATED_PROGRESS));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH01=1_M:0xH01=2\", RC_MULTIPLE_MEASURED)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH01=1_M:0xH01=2", RC_MULTIPLE_MEASURED));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH01=1_T:0xH01=2\", RC_INVALID_VALUE_FLAG)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH01=1_T:0xH01=2", RC_INVALID_VALUE_FLAG));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1_0xH01=2\", RC_INVALID_VALUE_FLAG)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1_0xH01=2", RC_INVALID_VALUE_FLAG));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1\", RC_MISSING_VALUE_MEASURED)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1", RC_MISSING_VALUE_MEASURED));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1$M:0xH03\", RC_MISSING_VALUE_MEASURED)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:R:0xH01=1$M:0xH03", RC_MISSING_VALUE_MEASURED));
  TEST("test_unparsable_lboard(\"STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02SM:0xH03\", RC_INVALID_VALUE_FLAG)", () => test_unparsable_lboard("STA:0xH00=0::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02SM:0xH03", RC_INVALID_VALUE_FLAG));
  TEST("test_unparsable_lboard(\"STA:0xH00=A::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02\", RC_INVALID_MEMORY_OPERAND)", () => test_unparsable_lboard("STA:0xH00=A::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02", RC_INVALID_MEMORY_OPERAND));
  TEST("test_unparsable_lboard(\"STA:0xH00=1A::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02\", RC_INVALID_LBOARD_FIELD)", () => test_unparsable_lboard("STA:0xH00=1A::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02", RC_INVALID_LBOARD_FIELD));
  TEST("test_unparsable_lboard(\"STA:0xH00=10xH01=1::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02\", RC_INVALID_LBOARD_FIELD)", () => test_unparsable_lboard("STA:0xH00=10xH01=1::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02", RC_INVALID_LBOARD_FIELD));
  TEST("test_unparsable_lboard(\"STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02=1=2\", RC_INVALID_VALUE)", () => test_unparsable_lboard("STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:0xH02=1=2", RC_INVALID_VALUE));
  TEST("test_unparsable_lboard(\"STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02=1=2\", RC_INVALID_LBOARD_FIELD)", () => test_unparsable_lboard("STA:0xH00=1::CAN:0xH00=2::SUB:0xH00=3::VAL:M:0xH02=1=2", RC_INVALID_LBOARD_FIELD));
    }

    public static void test_lboard()
    {
  

  TEST("test_simple_leaderboard", () => test_simple_leaderboard());
  TEST("test_start_and_cancel_same_frame", () => test_start_and_cancel_same_frame());
  TEST("test_start_and_submit_same_frame", () => test_start_and_submit_same_frame());
  TEST("test_start_and_submit_same_frame_hitcount", () => test_start_and_submit_same_frame_hitcount());

  TEST("test_start_and_conditions", () => test_start_and_conditions());
  TEST("test_start_or_conditions", () => test_start_or_conditions());

  TEST("test_start_resets_value", () => test_start_resets_value());

  TEST("test_cancel_or_conditions", () => test_cancel_or_conditions());

  TEST("test_submit_and_conditions", () => test_submit_and_conditions());
  TEST("test_submit_or_conditions", () => test_submit_or_conditions());

  TEST("test_progress", () => test_progress());

  TEST("test_value_from_hitcount", () => test_value_from_hitcount());
  TEST("test_value_from_addhits", () => test_value_from_addhits());
  TEST("test_value_from_float", () => test_value_from_float());
  TEST("test_value_from_float_scaled", () => test_value_from_float_scaled());
  TEST("test_value_from_division", () => test_value_from_division());
  TEST("test_maximum_value_from_conditions", () => test_maximum_value_from_conditions());
  TEST("test_measured_value_and_condition", () => test_measured_value_and_condition());

  test_unparsable_strings();
    }

}
