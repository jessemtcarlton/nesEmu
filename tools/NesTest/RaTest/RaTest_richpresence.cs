// Translated from rcheevos test_rc_richpresence.c (MIT licence, see src/NesCore/Achievements/Rcheevos/LICENSE-rcheevos.txt) by a one-time C-to-C# script;
// helper macros and a few non-translatable helpers are hand-written in RaTest.Helpers.cs.
#nullable disable
#pragma warning disable CS0219, CS0168, CS8981, CS0162
using NesCore.Achievements.Rcheevos;
using static NesCore.Achievements.Rcheevos.rc;
using static NesTest.RaTestFramework;
using static NesTest.RaTestCompat;

namespace NesTest;

static partial class RaTest_richpresence
{
    static void _assert_parse_richpresence(ref rc_richpresence_t richpresence, object buffer, int buffer_size, string script)
    {
  int size = default;
  richpresence = null;

  size = rc_richpresence_size_lines(script, null);
  ASSERT_NUM_GREATER_EQUALS(size, 0);
  ASSERT_NUM_LESS_EQUALS(size + 4, buffer_size);


  richpresence = rc_parse_richpresence(script);
  ASSERT_PTR_NOT_NULL(richpresence);
    }

    static void _assert_richpresence_output(rc_richpresence_t richpresence, memory_t memory, string expected_display_string)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  char[] output = new char[256];
  int result = default;

  eval_state = rc_init_eval_state(read_memory, memory);
  rc_update_richpresence(richpresence, eval_state);

  result = rc_get_richpresence_display_string(richpresence, output, output.Length, eval_state);
  ASSERT_STR_EQUALS(output, expected_display_string);
  ASSERT_NUM_EQUALS(result, strlen(expected_display_string));
    }

    public static void test_empty_script()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_DISPLAY_STRING);
  ASSERT_NUM_EQUALS(lines, 1);
    }

    static void test_simple_richpresence(string script, string expected_display_string)
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, cstr(script));
  _assert_richpresence_output(richpresence, memory, expected_display_string);
    }

    static void assert_buffer_boundary(rc_richpresence_t richpresence, memory_t memory, int buffersize, int expected_result, string expected_display_string)
    {
  rc_eval_state_t eval_state = new rc_eval_state_t();
  char[] output = new char[256];
  int result = default;

  eval_state = rc_init_eval_state(read_memory, memory);
  rc_update_richpresence(richpresence, eval_state);

  result = rc_get_richpresence_display_string(richpresence, output, buffersize, eval_state);
  ASSERT_NUM_EQUALS(result, expected_result);


  ASSERT_STR_EQUALS(output, expected_display_string);
    }

    public static void test_buffer_boundary()
    {
  byte[] ram = { 0x00, 0x00, 0x00, 0x01, 0x00 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[2048];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\nABCDEFGH");
  TEST("assert_buffer_boundary(richpresence, memory, 7, 8, \"ABCDEF\")", () => assert_buffer_boundary(richpresence, memory, 7, 8, "ABCDEF"));
  TEST("assert_buffer_boundary(richpresence, memory, 8, 8, \"ABCDEFG\")", () => assert_buffer_boundary(richpresence, memory, 8, 8, "ABCDEFG"));
  TEST("assert_buffer_boundary(richpresence, memory, 9, 8, \"ABCDEFGH\")", () => assert_buffer_boundary(richpresence, memory, 9, 8, "ABCDEFGH"));
  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:V\nFormatType=VALUE\n\nDisplay:\n@V(0xX0000)");
  TEST("assert_buffer_boundary(richpresence, memory, 9, 10, \"16,777,2\")", () => assert_buffer_boundary(richpresence, memory, 9, 10, "16,777,2"));
  TEST("assert_buffer_boundary(richpresence, memory, 10, 10, \"16,777,21\")", () => assert_buffer_boundary(richpresence, memory, 10, 10, "16,777,21"));
  TEST("assert_buffer_boundary(richpresence, memory, 11, 10, \"16,777,216\")", () => assert_buffer_boundary(richpresence, memory, 11, 10, "16,777,216"));
  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:L\n1=ABCDEFGH\n\nDisplay:\n@L(0xH0003)");
  TEST("assert_buffer_boundary(richpresence, memory, 7, 8, \"ABCDEF\")", () => assert_buffer_boundary(richpresence, memory, 7, 8, "ABCDEF"));
  TEST("assert_buffer_boundary(richpresence, memory, 8, 8, \"ABCDEFG\")", () => assert_buffer_boundary(richpresence, memory, 8, 8, "ABCDEFG"));
  TEST("assert_buffer_boundary(richpresence, memory, 9, 8, \"ABCDEFGH\")", () => assert_buffer_boundary(richpresence, memory, 9, 8, "ABCDEFGH"));
  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@L(0xH0003)");
  TEST("assert_buffer_boundary(richpresence, memory, 7, 25, \"[Unkno\")", () => assert_buffer_boundary(richpresence, memory, 7, 25, "[Unkno"));
  TEST("assert_buffer_boundary(richpresence, memory, 25, 25, \"[Unknown macro]L(0xH0003\")", () => assert_buffer_boundary(richpresence, memory, 25, 25, "[Unknown macro]L(0xH0003"));
  TEST("assert_buffer_boundary(richpresence, memory, 26, 25, \"[Unknown macro]L(0xH0003)\")", () => assert_buffer_boundary(richpresence, memory, 26, 25, "[Unknown macro]L(0xH0003)"));
  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:L\n0=\n1=A\n4=ABCD\n8=ABCDEFGH\n\nFormat:V\nFormatType=VALUE\n\nDisplay:\n@L(0xH0000)--@L(0xH0001)--@V(0xH0002)");
  TEST("assert_buffer_boundary(richpresence, memory, 8, 5, \"----0\")", () => assert_buffer_boundary(richpresence, memory, 8, 5, "----0"));
  ram[1] = (byte)(4);
  TEST("assert_buffer_boundary(richpresence, memory, 8, 9, \"--ABCD-\")", () => assert_buffer_boundary(richpresence, memory, 8, 9, "--ABCD-"));
  TEST("assert_buffer_boundary(richpresence, memory, 9, 9, \"--ABCD--\")", () => assert_buffer_boundary(richpresence, memory, 9, 9, "--ABCD--"));
  TEST("assert_buffer_boundary(richpresence, memory, 10, 9, \"--ABCD--0\")", () => assert_buffer_boundary(richpresence, memory, 10, 9, "--ABCD--0"));
  TEST("assert_buffer_boundary(richpresence, memory, 5, 9, \"--AB\")", () => assert_buffer_boundary(richpresence, memory, 5, 9, "--AB"));
  ram[2] = (byte)(123);
  TEST("assert_buffer_boundary(richpresence, memory, 10, 11, \"--ABCD--1\")", () => assert_buffer_boundary(richpresence, memory, 10, 11, "--ABCD--1"));
  TEST("assert_buffer_boundary(richpresence, memory, 11, 11, \"--ABCD--12\")", () => assert_buffer_boundary(richpresence, memory, 11, 11, "--ABCD--12"));
  TEST("assert_buffer_boundary(richpresence, memory, 12, 11, \"--ABCD--123\")", () => assert_buffer_boundary(richpresence, memory, 12, 11, "--ABCD--123"));
  TEST("assert_buffer_boundary(richpresence, memory, 2, 11, \"-\")", () => assert_buffer_boundary(richpresence, memory, 2, 11, "-"));
    }

    public static void test_conditional_display_simple()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?0xH0000=0?Zero\n?0xH0000=1?One\nOther");
  _assert_richpresence_output(richpresence, memory, "Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "One");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "Other");
    }

    public static void test_conditional_display_after_default()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\nOther\n?0xH0000=0?Zero\n?0xH0000=1?One");
  _assert_richpresence_output(richpresence, memory, "Other");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Other");
    }

    public static void test_conditional_display_no_default()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Display:\n?0xH0000=0?Zero", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_DISPLAY_STRING);
  ASSERT_NUM_EQUALS(lines, 3);
    }

    public static void test_conditional_display_common_condition()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?0xH0000=0_0xH0001=18?First\n?0xH0000=0?Second\nThird");
  _assert_richpresence_output(richpresence, memory, "First");


  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Second");


  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Third");



  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?0xH0000=0?First\n?0xH0000=0_0xH0001=18?Second\nThird");


  ram[0] = (byte)(0);
  ram[1] = (byte)(18);
  _assert_richpresence_output(richpresence, memory, "First");


  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "First");


  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Third");
    }

    public static void test_conditional_display_duplicated_condition()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?0xH0000=0?First\n?0xH0000=0?Second\nThird");
  _assert_richpresence_output(richpresence, memory, "First");



  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Third");
    }

    public static void test_conditional_display_invalid_condition_logic()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Display:\n?BANANA?Zero\nDefault", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines, 2);
    }

    public static void test_conditional_display_extra_characters_after_logic()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Display:\n?0xH1234=6)?Zero\nDefault", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_OPERATOR);
  ASSERT_NUM_EQUALS(lines, 2);
    }

    public static void test_conditional_display_shared_lookup()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n?0xH0001=1?One @Points(0xL0002)\n?0xH0001=0?Zero @Points(0xL0002)\nDefault @Points(0xL0002)");
  _assert_richpresence_output(richpresence, memory, "Default 4");

  ram[1] = (byte)(1);
  ram[2] = (byte)(24);
  _assert_richpresence_output(richpresence, memory, "One 8");

  ram[1] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Zero 8");
    }

    public static void test_conditional_display_whitespace_text()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?0xH0000=0?  \n?0xH0000=1?One\nOther");
  _assert_richpresence_output(richpresence, memory, "  ");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "One");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "Other");
    }

    public static void test_macro_value()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001) Points");
  _assert_richpresence_output(richpresence, memory, "13,330 Points");

  ram[1] = (byte)(20);
  _assert_richpresence_output(richpresence, memory, "13,332 Points");
    }

    public static void test_macro_value_nibble()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0xL0001)@Points(0xH0001) Points");
  _assert_richpresence_output(richpresence, memory, "218 Points");

  ram[1] = (byte)(20);
  _assert_richpresence_output(richpresence, memory, "420 Points");


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0xH0001)@Points(0xL0001) Points");
  _assert_richpresence_output(richpresence, memory, "204 Points");
    }

    public static void test_macro_value_bcd()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(b0xH0001) Points");
  _assert_richpresence_output(richpresence, memory, "12 Points");

  ram[1] = (byte)(20);
  _assert_richpresence_output(richpresence, memory, "14 Points");
    }

    public static void test_macro_value_bitcount()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Bits\nFormatType=VALUE\n\nDisplay:\n@Bits(0xK0001) Bits");
  _assert_richpresence_output(richpresence, memory, "2 Bits");

  ram[1] = (byte)(0x76);
  _assert_richpresence_output(richpresence, memory, "5 Bits");
    }

    public static void test_conditional_display_indirect()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?I:0xH0000_0xH0002=h01?True\nFalse\n");
  _assert_richpresence_output(richpresence, memory, "False");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "False");

  ram[3] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "True");
    }

    public static void test_conditional_display_unnecessary_measured()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?M:0xH0000=0?Zero\n?0xH0000=1?One\nOther");
  _assert_richpresence_output(richpresence, memory, "Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "One");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "Other");
    }

    public static void test_conditional_display_unnecessary_measured_indirect()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?I:0xH0000_M:0xH0002=h01?True\nFalse\n");
  _assert_richpresence_output(richpresence, memory, "False");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "False");

  ram[3] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "True");
    }

    public static void test_conditional_display_invalid()
    {
  int lines_read = 0;
  ASSERT_NUM_EQUALS(rc_richpresence_size_lines("Display:\n?I:0x0x0000=1?True\nFalse\n", ref lines_read), RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines_read, 2);

  ASSERT_NUM_EQUALS(rc_richpresence_size_lines("Display:\n?0x0000=1 0x0001=2?True\nFalse\n", ref lines_read), RC_INVALID_OPERATOR);
  ASSERT_NUM_EQUALS(lines_read, 2);

  ASSERT_NUM_EQUALS(rc_richpresence_size_lines("Display:\n?0x0000=1)?True\nFalse\n", ref lines_read), RC_INVALID_OPERATOR);
  ASSERT_NUM_EQUALS(lines_read, 2);
    }

    public static void test_conditional_display_trailing_addaddress()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n?I:0xH0000_M:0xH0002=h01_I:0xH0000*2?True\n@Number(I:0xH0001_M:0xH0000_Q:0xH0004=8)\n");

  _assert_richpresence_output(richpresence, memory, "0");

  ram[1] = (byte)(3);
  ram[4] = (byte)(8);
  _assert_richpresence_output(richpresence, memory, "171");

  ram[2] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "True");
    }

    public static void test_macro_value_adjusted_negative()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001_V-10000) Points");
  _assert_richpresence_output(richpresence, memory, "3,330 Points");

  ram[2] = (byte)(7);
  _assert_richpresence_output(richpresence, memory, "-8,190 Points");
    }

    public static void test_macro_value_from_formula()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0xH0001*100_0xH0002) Points");
  _assert_richpresence_output(richpresence, memory, "1,852 Points");

  ram[1] = (byte)(32);
  _assert_richpresence_output(richpresence, memory, "3,252 Points");
    }

    public static void test_macro_value_from_hits()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Hits\nFormatType=VALUE\n\nDisplay:\n@Hits(M:0xH01=1) Hits");
  _assert_richpresence_output(richpresence, memory, "0 Hits");

  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "1 Hits");
  _assert_richpresence_output(richpresence, memory, "2 Hits");
  _assert_richpresence_output(richpresence, memory, "3 Hits");
    }

    public static void test_macro_value_from_indirect()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Value\nFormatType=VALUE\n\nDisplay:\nPointing at @Value(I:0xH00_M:0xH01)");
  _assert_richpresence_output(richpresence, memory, "Pointing at 18");


  ram[1] = (byte)(99);
  _assert_richpresence_output(richpresence, memory, "Pointing at 99");


  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Pointing at 52");
    }

    public static void test_macro_value_divide_by_zero()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Value\nFormatType=VALUE\n\nDisplay:\nResult is @Value(0xH02/0xH00)");
  _assert_richpresence_output(richpresence, memory, "Result is 0");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Result is 52");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "Result is 26");
    }

    public static void test_macro_value_divide_by_self()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Value\nFormatType=VALUE\n\nDisplay:\nResult is @Value(0xH02/0xH02)");
  _assert_richpresence_output(richpresence, memory, "Result is 1");

  ram[2] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Result is 1");

  ram[2] = (byte)(32);
  _assert_richpresence_output(richpresence, memory, "Result is 1");

  ram[2] = (byte)(255);
  _assert_richpresence_output(richpresence, memory, "Result is 1");

  ram[2] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Result is 0");
    }

    public static void test_macro_value_remember_recall()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Value\nFormatType=VALUE\n\nDisplay:\nResult is @Value(A:0xH02*2_K:1_M:{recall}*3)");
  _assert_richpresence_output(richpresence, memory, "Result is 315");

  ram[2] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Result is 9");

  ram[2] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Result is 3");
    }

    public static void test_macro_value_invalid()
    {
  ASSERT_NUM_EQUALS(rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x0x0001) Points", null), RC_INVALID_MEMORY_OPERAND);
    }

    public static void test_macro_value_invalid_extralong_legacy()
    {

  ASSERT_NUM_EQUALS(rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0xXc25edd2eS0xX2a7d7aa8S0xX3e1b11fdSOxX0fc93b37S0xXfdc63bc7S0xX03d3ce95S0xX548352c8S0xX3b154129) Points", null), RC_INVALID_VALUE);
    }

    public static void test_macro_value_measured_if()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(Q:0xH000=0_M:0x 0001) Points");
  _assert_richpresence_output(richpresence, memory, "13,330 Points");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "0 Points");

  ram[1] = (byte)(20);
  _assert_richpresence_output(richpresence, memory, "0 Points");

  ram[0] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "13,332 Points");
    }

    public static void test_multiple_macros()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Number\nFormatType=VALUE\n\nDisplay:\n@Number(0x 0001) Points | @Number(A:0xH0002_A:0xH0003_M:0xH0004) Items");
  _assert_richpresence_output(richpresence, memory, "13,330 Points | 309 Items");

  ram[2] = (byte)(0x05);
  _assert_richpresence_output(richpresence, memory, "1,298 Points | 262 Items");


  ASSERT_PTR_NULL(richpresence.values);
    }

    public static void test_macro_hundreds()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Value\nFormatType=HUNDREDS\n\nDisplay:\nResult is @Value(0xH00)");
  _assert_richpresence_output(richpresence, memory, "Result is 0");

  ram[0] = (byte)(18);
  _assert_richpresence_output(richpresence, memory, "Result is 1,800");

  ram[0] = (byte)(255);
  _assert_richpresence_output(richpresence, memory, "Result is 25,500");

  ram[0] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Result is 0");
    }

    public static void test_macro_frames()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Frames\nFormatType=FRAMES\n\nDisplay:\n@Frames(0x 0001)");
  _assert_richpresence_output(richpresence, memory, "3:42.16");

  ram[1] = (byte)(20);
  _assert_richpresence_output(richpresence, memory, "3:42.20");
    }

    static void test_macro_float(string format, uint value, string expected)
    {
  byte[] ram = new byte[4];
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] script = new char[128];
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);
  ram[0] = (byte)((value & 0xFF));
  ram[1] = (byte)((value >> 8) & 0xFF);
  ram[2] = (byte)((value >> 16) & 0xFF);
  ram[3] = (byte)((value >> 24) & 0xFF);

  snprintf(script, script.Length, "Format:N\nFormatType=%s\n\nDisplay:\n@N(fF0000)", format);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, cstr(script));
  _assert_richpresence_output(richpresence, memory, expected);
    }

    public static void test_macro_lookup_simple()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_macro_lookup_with_inline_comment()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n// Zero\n0=Zero\n// One\n1=One\n//2=Two\n\nDisplay:\nAt @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_macro_lookup_hex_keys()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0x00=Zero\n0x01=One\n\nDisplay:\nAt @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_macro_lookup_default()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n*=Star\n\nDisplay:\nAt @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At Star");
    }

    public static void test_macro_lookup_crlf()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\r\n0=Zero\r\n1=One\r\n\r\nDisplay:\r\nAt @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_macro_lookup_after_display()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\nAt @Location(0xH0000)\n\nLookup:Location\n0=Zero\n1=One");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_macro_lookup_from_formula()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000*0.5)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At One");
    }

    public static void test_macro_lookup_from_indirect()
    {
  byte[] ram = { 0x00, 0x00, 0x01, 0x00, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nDisplay:\nAt @Location(I:0xH0000=0_M:0xH0001)");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At Zero");
    }

    public static void test_macro_lookup_repeated()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000), Near @Location(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero, Near Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One, Near One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At , Near ");
    }

    public static void test_macro_lookup_shared()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000), Near @Location(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "At Zero, Near ");

  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At Zero, Near One");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One, Near One");
    }

    public static void test_macro_lookup_multiple()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nLookup:Location2\n0=zero\n1=one\n\nDisplay:\nAt @Location(0xH0000), Near @Location2(0xH0000)");
  _assert_richpresence_output(richpresence, memory, "At Zero, Near zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One, Near one");

  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At , Near ");
    }

    public static void test_macro_lookup_and_value()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0=Zero\n1=One\n\nFormat:Location2\nFormatType=VALUE\n\nDisplay:\nAt @Location(0xH0000), Near @Location2(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "At Zero, Near 18");

  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At Zero, Near 1");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One, Near 1");
    }

    public static void test_macro_lookup_negative_value()
    {
  byte[] ram = { 0x00, 0x00, 0x00, 0x00, 0x00 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Diff\n0=Zero\n1=One\n-1=Negative One\n\nDisplay:\nDiff=@Diff(B:0xH0000_M:0xH0001)");
  _assert_richpresence_output(richpresence, memory, "Diff=Zero");

  ram[1] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Diff=One");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "Diff=Zero");

  ram[1] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Diff=Negative One");
    }

    public static void test_macro_lookup_value_with_whitespace()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Location\n0= Zero \n1= One \n\nDisplay:\nAt '@Location(0xH0000)' ");
  _assert_richpresence_output(richpresence, memory, "At ' Zero ' ");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At ' One ' ");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At '' ");
    }

    public static void test_macro_lookup_mapping_repeated()
    {
  byte[] ram = { 0x00, 0x04, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:OddOrEven\n0=Even\n1=Odd\n2=Even\n3=Odd\n4=Even\n5=Odd\n\nDisplay:\nFirst:@OddOrEven(0xH0000), Second:@OddOrEven(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "First:Even, Second:Even");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "First:Odd, Second:Even");

  ram[0] = (byte)(2);
  ram[1] = (byte)(3);
  _assert_richpresence_output(richpresence, memory, "First:Even, Second:Odd");
    }

    public static void test_macro_lookup_mapping_repeated_csv()
    {
  byte[] ram = { 0x00, 0x04, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:OddOrEven\n0,2,4=Even\n1,3,5=Odd\n\nDisplay:\nFirst:@OddOrEven(0xH0000), Second:@OddOrEven(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "First:Even, Second:Even");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "First:Odd, Second:Even");

  ram[0] = (byte)(2);
  ram[1] = (byte)(3);
  _assert_richpresence_output(richpresence, memory, "First:Even, Second:Odd");
    }

    public static void test_macro_lookup_mapping_merged()
    {
  byte[] ram = { 0x00, 0x04, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Place\n0=First\n1=First\n2=First\n3=Second\n4=Second\n5=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "First:First, Second:Second");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "First:First, Second:Second");

  ram[0] = (byte)(5);
  ram[1] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "First:Second, Second:First");

  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.first, 0);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.last, 2);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.right.first, 3);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.right.last, 5);
  ASSERT_PTR_NULL(richpresence.first_lookup.root.right.right);
    }

    public static void test_macro_lookup_mapping_range()
    {
  byte[] ram = { 0x00, 0x04, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Place\n0-2=First\n5,3-4=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)");
  _assert_richpresence_output(richpresence, memory, "First:First, Second:Second");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "First:First, Second:Second");

  ram[0] = (byte)(5);
  ram[1] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "First:Second, Second:First");

  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.first, 0);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.last, 2);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.right.first, 3);
  ASSERT_NUM_EQUALS(richpresence.first_lookup.root.right.last, 5);
  ASSERT_PTR_NULL(richpresence.first_lookup.root.right.right);
    }

    public static void test_macro_lookup_mapping_range_overlap()
    {
  int result = default;
  int lines = default;


  result = rc_richpresence_size_lines("Lookup:Place\n2=First\n2=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_DUPLICATED_VALUE);
  ASSERT_NUM_EQUALS(lines, 3);


  result = rc_richpresence_size_lines("Lookup:Place\n0-2=First\n2-5=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_DUPLICATED_VALUE);
  ASSERT_NUM_EQUALS(lines, 3);


  result = rc_richpresence_size_lines("Lookup:Place\n0-2=First\n2,4-5=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_DUPLICATED_VALUE);
  ASSERT_NUM_EQUALS(lines, 3);


  result = rc_richpresence_size_lines("Lookup:Place\n0-2=First\n1,2,4-5=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_DUPLICATED_VALUE);
  ASSERT_NUM_EQUALS(lines, 3);


  result = rc_richpresence_size_lines("Lookup:Place\n2=First\n1-5=Second\n\nDisplay:\nFirst:@Place(0xH0000), Second:@Place(0xH0001)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_DUPLICATED_VALUE);
  ASSERT_NUM_EQUALS(lines, 3);
    }

    public static void test_macro_lookup_invalid()
    {
  int result = default;
  int lines = default;


  result = rc_richpresence_size_lines("Lookup:Location\nOx0=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_CONST_OPERAND);
  ASSERT_NUM_EQUALS(lines, 2);


  result = rc_richpresence_size_lines("Lookup:Location\n0xO=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_CONST_OPERAND);
  ASSERT_NUM_EQUALS(lines, 2);


  result = rc_richpresence_size_lines("Lookup:Location\nZero=Zero\n1=One\n\nDisplay:\nAt @Location(0xH0000)", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_CONST_OPERAND);
  ASSERT_NUM_EQUALS(lines, 2);
    }

    public static void test_macro_escaped()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n\\@Points(0x 0001) \\@@Points(0x 0001) Points");
  _assert_richpresence_output(richpresence, memory, "@Points(0x 0001) @13,330 Points");
    }

    public static void test_macro_undefined()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@Points(0x 0001) Points");
  _assert_richpresence_output(richpresence, memory, "[Unknown macro]Points(0x 0001) Points");
    }

    public static void test_macro_undefined_at_end_of_line()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);




  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@Points(0x 0001)");
  _assert_richpresence_output(richpresence, memory, "[Unknown macro]Points(0x 0001)");
    }

    public static void test_macro_unterminated()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);


  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0x 0001");
  _assert_richpresence_output(richpresence, memory, "@Points(0x 0001");




  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@Points(0x 0001");
  _assert_richpresence_output(richpresence, memory, "@Points(0x 0001");
    }

    public static void test_macro_without_parameter()
    {
  int result = default;
  int lines = default;

  result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points Points", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_VALUE);
  ASSERT_NUM_EQUALS(lines, 5);

  result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points() Points", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    public static void test_macro_without_parameter_conditional_display()
    {
  int result = default;
  int lines = default;

  result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n?0x0h0001=1?@Points Points\nDefault", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_VALUE);
  ASSERT_NUM_EQUALS(lines, 5);

  result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n?0x0h0001=1?@Points() Points\nDefault", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    public static void test_macro_non_numeric_parameter()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(Zero) Points", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    public static void test_macro_mathematic_chain()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(0xH1234 + 5) Points", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_OPERATOR);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    public static void test_macro_invalid_recall_chain()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Format:Points\nFormatType=VALUE\n\nDisplay:\n@Points(K:{recall}+6_A:{recall}_M:0) Points", ref lines);
  ASSERT_NUM_EQUALS(result, RC_INVALID_MEMORY_OPERAND);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    static void test_builtin_macro(string macro, string expected)
    {
  byte[] ram = { 0x39, 0x30 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] script = new char[128];
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  snprintf(script, script.Length, "Display:\n@%s(0x 0)", macro);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, cstr(script));
  _assert_richpresence_output(richpresence, memory, expected);
    }

    static void test_builtin_macro_float(string macro, string expected)
    {
  byte[] ram = { 0x92, 0x44, 0x9A, 0x42 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] script = new char[128];
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  snprintf(script, script.Length, "Display:\n@%s(fF0000)", macro);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, cstr(script));
  _assert_richpresence_output(richpresence, memory, expected);
    }

    public static void test_builtin_macro_unsigned_large()
    {
  byte[] ram = { 0x85, 0xE2, 0x59, 0xC7 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[256];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@Unsigned(0xX0)");
  _assert_richpresence_output(richpresence, memory, "3,344,556,677");
    }

    public static void test_builtin_macro_override()
    {
  byte[] ram = { 0x39, 0x30 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Number\nFormatType=SECS\n\nDisplay:\n@Number(0x 0)");
  _assert_richpresence_output(richpresence, memory, "3h25:45");
    }

    public static void test_unformatted_legacy()
    {
  byte[] ram = { 0x39, 0x30 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[512];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Format:Unformatted\nFormatType=VALUE\n\nDisplay:\n@Unformatted(0x 0)");
  _assert_richpresence_output(richpresence, memory, "12345");
    }

    public static void test_asciichar()
    {
  byte[] ram = { (byte)'K', (byte)'e', (byte)'n', (byte)'\0', (byte)'V', (byte)'e', (byte)'g', (byte)'a', 1 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Lookup:Round\n0= (Round 1)\n1= (Round 2)\n\n" +
      "Display:\n@ASCIIChar(0xH0)@ASCIIChar(0xH1)@ASCIIChar(0xH2)@ASCIIChar(0xH3) vs @ASCIIChar(0xH4)@ASCIIChar(0xH5)@ASCIIChar(0xH6)@ASCIIChar(0xH7)@Round(0xH8)");
  _assert_richpresence_output(richpresence, memory, "Ken vs Vega (Round 2)");

  ram[0] = (byte)('R'); ram[1] = (byte)('o'); ram[2] = (byte)('s'); ram[3] = (byte)('e');
  ram[4] = (byte)('K'); ram[5] = (byte)('e'); ram[6] = (byte)('n'); ram[7] = (byte)('\0');
  ram[8] = (byte)(0);
  _assert_richpresence_output(richpresence, memory, "Rose vs Ken (Round 1)");
    }

    static void test_ascii8(byte c1, byte c2, byte c3, byte c4, byte c5, byte c6, byte c7, byte c8, string expected)
    {
  byte[] ram = new byte[9];
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  ram[0] = (byte)(c1); ram[1] = (byte)(c2); ram[2] = (byte)(c3); ram[3] = (byte)(c4);
  ram[4] = (byte)(c5); ram[5] = (byte)(c6); ram[6] = (byte)(c7); ram[7] = (byte)(c8);
  ram[8] = (byte)('~');

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@ASCIIChar(0xH0)@ASCIIChar(0xH1)@ASCIIChar(0xH2)@ASCIIChar(0xH3)@ASCIIChar(0xH4)@ASCIIChar(0xH5)@ASCIIChar(0xH6)@ASCIIChar(0xH7)");
  _assert_richpresence_output(richpresence, memory, expected);
    }

    static void test_unicode4(ushort c1, ushort c2, ushort c3, ushort c4, string expected)
    {
  byte[] ram = new byte[10];
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  ram[0] = (byte)(c1 & 0xFF); ram[1] = (byte)((c1 >> 8) & 0xFF);
  ram[2] = (byte)(c2 & 0xFF); ram[3] = (byte)((c2 >> 8) & 0xFF);
  ram[4] = (byte)(c3 & 0xFF); ram[5] = (byte)((c3 >> 8) & 0xFF);
  ram[6] = (byte)(c4 & 0xFF); ram[7] = (byte)((c4 >> 8) & 0xFF);
  ram[8] = (byte)('~'); ram[9] = (byte)('\0');

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Display:\n@UnicodeChar(0x 0)@UnicodeChar(0x 2)@UnicodeChar(0x 4)@UnicodeChar(0x 6)");
  _assert_richpresence_output(richpresence, memory, expected);
    }

    public static void test_random_text_between_sections()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "Locations are fun!\nLookup:Location\n0=Zero\n1=One\n\nDisplay goes here\nDisplay:\nAt @Location(0xH0000)\n\nWritten by User3");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_comments()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "// Locations are fun!\nLookup:Location // lookup\n0=Zero // 0\n1=One // 1\n\n//Display goes here\nDisplay: // display\nAt @Location(0xH0000) // text\n\n//Written by User3");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_comments_between_lines()
    {
  byte[] ram = { 0x00, 0x12, 0x34, 0xAB, 0x56 };
  memory_t memory = new memory_t();
  rc_richpresence_t richpresence = null;
  char[] buffer = new char[1024];

  memory.ram = ram;
  memory.size = (int)(ram.Length);

  _assert_parse_richpresence(ref richpresence, buffer, buffer.Length, "// Locations are fun!\nLookup:Location\n// lookup\n0=Zero\n// 0\n1=One\n// 1\n\n//Display goes here\nDisplay:\n// display\nAt @Location(0xH0000)\n// text\n\n//Written by User3");
  _assert_richpresence_output(richpresence, memory, "At Zero");

  ram[0] = (byte)(1);
  _assert_richpresence_output(richpresence, memory, "At One");


  ram[0] = (byte)(2);
  _assert_richpresence_output(richpresence, memory, "At ");
    }

    public static void test_display_string_comment_only()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Display:\n// This is a comment\n// And another\n// And some whitespace", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_DISPLAY_STRING);
  ASSERT_NUM_EQUALS(lines, 5);
    }

    public static void test_display_string_comment_with_blank_line()
    {
  int lines = default;
  int result = rc_richpresence_size_lines("Display:\n// This is a comment\n// And another\n\n// And some whitespace", ref lines);
  ASSERT_NUM_EQUALS(result, RC_MISSING_DISPLAY_STRING);
  ASSERT_NUM_EQUALS(lines, 4);
    }

    public static void test_richpresence()
    {
  

  TEST("test_empty_script", () => test_empty_script());


  TEST("test_simple_richpresence(\"Display:\\nHello, world!\", \"Hello, world!\")", () => test_simple_richpresence("Display:\nHello, world!", "Hello, world!"));
  TEST("test_simple_richpresence(\"Display:\\nWhat \", \"What \")", () => test_simple_richpresence("Display:\nWhat ", "What "));
  TEST("test_simple_richpresence(\"Display:\\n    \", \"    \")", () => test_simple_richpresence("Display:\n    ", "    "));
  TEST("test_simple_richpresence(\"Display:\\nWhat // Where\", \"What\")", () => test_simple_richpresence("Display:\nWhat // Where", "What"));
  TEST("test_simple_richpresence(\"Display:\\nWhat \\\\// Where\", \"What // Where\")", () => test_simple_richpresence("Display:\nWhat \\// Where", "What // Where"));
  TEST("test_simple_richpresence(\"Display:\\nWhat \\\\\\\\ Where\", \"What \\\\ Where\")", () => test_simple_richpresence("Display:\nWhat \\\\ Where", "What \\ Where"));
  TEST("test_simple_richpresence(\"Display:\\nWhat \\\\/// Where\", \"What /\")", () => test_simple_richpresence("Display:\nWhat \\/// Where", "What /"));
  TEST("test_simple_richpresence(\"Display:\\nWhat \\\\\", \"What \")", () => test_simple_richpresence("Display:\nWhat \\", "What "));
  TEST("test_simple_richpresence(\"Display:\\nWhat\\n\\nWhere\", \"What\")", () => test_simple_richpresence("Display:\nWhat\n\nWhere", "What"));
  test_buffer_boundary();


  TEST("test_conditional_display_simple", () => test_conditional_display_simple());
  TEST("test_conditional_display_after_default", () => test_conditional_display_after_default());
  TEST("test_conditional_display_no_default", () => test_conditional_display_no_default());
  TEST("test_conditional_display_common_condition", () => test_conditional_display_common_condition());
  TEST("test_conditional_display_duplicated_condition", () => test_conditional_display_duplicated_condition());
  TEST("test_conditional_display_invalid_condition_logic", () => test_conditional_display_invalid_condition_logic());
  TEST("test_conditional_display_extra_characters_after_logic", () => test_conditional_display_extra_characters_after_logic());
  TEST("test_conditional_display_shared_lookup", () => test_conditional_display_shared_lookup());
  TEST("test_conditional_display_whitespace_text", () => test_conditional_display_whitespace_text());
  TEST("test_conditional_display_indirect", () => test_conditional_display_indirect());
  TEST("test_conditional_display_unnecessary_measured", () => test_conditional_display_unnecessary_measured());
  TEST("test_conditional_display_unnecessary_measured_indirect", () => test_conditional_display_unnecessary_measured_indirect());
  TEST("test_conditional_display_invalid", () => test_conditional_display_invalid());
  TEST("test_conditional_display_trailing_addaddress", () => test_conditional_display_trailing_addaddress());


  TEST("test_macro_value", () => test_macro_value());
  TEST("test_macro_value_nibble", () => test_macro_value_nibble());
  TEST("test_macro_value_bcd", () => test_macro_value_bcd());
  TEST("test_macro_value_bitcount", () => test_macro_value_bitcount());
  TEST("test_macro_value_adjusted_negative", () => test_macro_value_adjusted_negative());
  TEST("test_macro_value_from_formula", () => test_macro_value_from_formula());
  TEST("test_macro_value_from_hits", () => test_macro_value_from_hits());
  TEST("test_macro_value_from_indirect", () => test_macro_value_from_indirect());
  TEST("test_macro_value_divide_by_zero", () => test_macro_value_divide_by_zero());
  TEST("test_macro_value_divide_by_self", () => test_macro_value_divide_by_self());
  TEST("test_macro_value_remember_recall", () => test_macro_value_remember_recall());
  TEST("test_macro_value_invalid", () => test_macro_value_invalid());
  TEST("test_macro_value_invalid_extralong_legacy", () => test_macro_value_invalid_extralong_legacy());
  TEST("test_macro_value_measured_if", () => test_macro_value_measured_if());
  TEST("test_multiple_macros", () => test_multiple_macros());


  TEST("test_macro_hundreds", () => test_macro_hundreds());


  TEST("test_macro_frames", () => test_macro_frames());


  TEST("test_macro_float(\"VALUE\", 0x429A4492, \"77\")", () => test_macro_float("VALUE", 0x429A4492, "77"));
  TEST("test_macro_float(\"FLOAT1\", 0x429A4492, \"77.1\")", () => test_macro_float("FLOAT1", 0x429A4492, "77.1"));
  TEST("test_macro_float(\"FLOAT2\", 0x429A4492, \"77.13\")", () => test_macro_float("FLOAT2", 0x429A4492, "77.13"));
  TEST("test_macro_float(\"FLOAT3\", 0x429A4492, \"77.134\")", () => test_macro_float("FLOAT3", 0x429A4492, "77.134"));
  TEST("test_macro_float(\"FLOAT4\", 0x429A4492, \"77.1339\")", () => test_macro_float("FLOAT4", 0x429A4492, "77.1339"));
  TEST("test_macro_float(\"FLOAT5\", 0x429A4492, \"77.13393\")", () => test_macro_float("FLOAT5", 0x429A4492, "77.13393"));
  TEST("test_macro_float(\"FLOAT6\", 0x429A4492, \"77.133926\")", () => test_macro_float("FLOAT6", 0x429A4492, "77.133926"));
  TEST("test_macro_float(\"VALUE\", 0xC0000000, \"-2\")", () => test_macro_float("VALUE", 0xC0000000, "-2"));
  TEST("test_macro_float(\"FLOAT1\", 0xC0000000, \"-2.0\")", () => test_macro_float("FLOAT1", 0xC0000000, "-2.0"));
  TEST("test_macro_float(\"FLOAT6\", 0xC0000000, \"-2.000000\")", () => test_macro_float("FLOAT6", 0xC0000000, "-2.000000"));
  TEST("test_macro_float(\"SECS\", 0x429A4492, \"1:17\")", () => test_macro_float("SECS", 0x429A4492, "1:17"));
  TEST("test_macro_lookup_simple", () => test_macro_lookup_simple());
  TEST("test_macro_lookup_with_inline_comment", () => test_macro_lookup_with_inline_comment());
  TEST("test_macro_lookup_hex_keys", () => test_macro_lookup_hex_keys());
  TEST("test_macro_lookup_default", () => test_macro_lookup_default());
  TEST("test_macro_lookup_crlf", () => test_macro_lookup_crlf());
  TEST("test_macro_lookup_after_display", () => test_macro_lookup_after_display());
  TEST("test_macro_lookup_from_formula", () => test_macro_lookup_from_formula());
  TEST("test_macro_lookup_from_indirect", () => test_macro_lookup_from_indirect());
  TEST("test_macro_lookup_repeated", () => test_macro_lookup_repeated());
  TEST("test_macro_lookup_shared", () => test_macro_lookup_shared());
  TEST("test_macro_lookup_multiple", () => test_macro_lookup_multiple());
  TEST("test_macro_lookup_and_value", () => test_macro_lookup_and_value());
  TEST("test_macro_lookup_negative_value", () => test_macro_lookup_negative_value());
  TEST("test_macro_lookup_value_with_whitespace", () => test_macro_lookup_value_with_whitespace());
  TEST("test_macro_lookup_mapping_repeated", () => test_macro_lookup_mapping_repeated());
  TEST("test_macro_lookup_mapping_repeated_csv", () => test_macro_lookup_mapping_repeated_csv());
  TEST("test_macro_lookup_mapping_merged", () => test_macro_lookup_mapping_merged());
  TEST("test_macro_lookup_mapping_range", () => test_macro_lookup_mapping_range());
  TEST("test_macro_lookup_mapping_range_overlap", () => test_macro_lookup_mapping_range_overlap());
  TEST("test_macro_lookup_invalid", () => test_macro_lookup_invalid());


  TEST("test_macro_escaped", () => test_macro_escaped());


  TEST("test_macro_undefined", () => test_macro_undefined());
  TEST("test_macro_undefined_at_end_of_line", () => test_macro_undefined_at_end_of_line());
  TEST("test_macro_unterminated", () => test_macro_unterminated());
  TEST("test_macro_without_parameter", () => test_macro_without_parameter());
  TEST("test_macro_without_parameter_conditional_display", () => test_macro_without_parameter_conditional_display());
  TEST("test_macro_non_numeric_parameter", () => test_macro_non_numeric_parameter());
  TEST("test_macro_mathematic_chain", () => test_macro_mathematic_chain());
  TEST("test_macro_invalid_recall_chain", () => test_macro_invalid_recall_chain());


  TEST("test_builtin_macro(\"Number\", \"12,345\")", () => test_builtin_macro("Number", "12,345"));
  TEST("test_builtin_macro(\"Score\", \"012345\")", () => test_builtin_macro("Score", "012345"));
  TEST("test_builtin_macro(\"Centiseconds\", \"2:03.45\")", () => test_builtin_macro("Centiseconds", "2:03.45"));
  TEST("test_builtin_macro(\"Seconds\", \"3h25:45\")", () => test_builtin_macro("Seconds", "3h25:45"));
  TEST("test_builtin_macro(\"Minutes\", \"205h45\")", () => test_builtin_macro("Minutes", "205h45"));
  TEST("test_builtin_macro(\"SecondsAsMinutes\", \"3h25\")", () => test_builtin_macro("SecondsAsMinutes", "3h25"));
  TEST("test_builtin_macro(\"ASCIIChar\", \"?\")", () => test_builtin_macro("ASCIIChar", "?"));
  TEST("test_builtin_macro(\"UnicodeChar\", U8(\"\\u00E3\\u0080\\u00B9\"))", () => test_builtin_macro("UnicodeChar", U8("\u00E3\u0080\u00B9")));
  TEST("test_builtin_macro_float(\"Float1\", \"77.1\")", () => test_builtin_macro_float("Float1", "77.1"));
  TEST("test_builtin_macro_float(\"Float2\", \"77.13\")", () => test_builtin_macro_float("Float2", "77.13"));
  TEST("test_builtin_macro_float(\"Float3\", \"77.134\")", () => test_builtin_macro_float("Float3", "77.134"));
  TEST("test_builtin_macro_float(\"Float4\", \"77.1339\")", () => test_builtin_macro_float("Float4", "77.1339"));
  TEST("test_builtin_macro_float(\"Float5\", \"77.13393\")", () => test_builtin_macro_float("Float5", "77.13393"));
  TEST("test_builtin_macro_float(\"Float6\", \"77.133926\")", () => test_builtin_macro_float("Float6", "77.133926"));
  TEST("test_builtin_macro(\"Fixed1\", \"1,234.5\")", () => test_builtin_macro("Fixed1", "1,234.5"));
  TEST("test_builtin_macro(\"Fixed2\", \"123.45\")", () => test_builtin_macro("Fixed2", "123.45"));
  TEST("test_builtin_macro(\"Fixed3\", \"12.345\")", () => test_builtin_macro("Fixed3", "12.345"));
  TEST("test_builtin_macro(\"Unsigned\", \"12,345\")", () => test_builtin_macro("Unsigned", "12,345"));
  TEST("test_builtin_macro(\"Unformatted\", \"12345\")", () => test_builtin_macro("Unformatted", "12345"));
  TEST("test_builtin_macro_unsigned_large", () => test_builtin_macro_unsigned_large());
  TEST("test_builtin_macro_override", () => test_builtin_macro_override());
  TEST("test_unformatted_legacy", () => test_unformatted_legacy());


  TEST("test_asciichar", () => test_asciichar());
  TEST("test_ascii8(0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, \"\")", () => test_ascii8(0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, ""));
  TEST("test_ascii8(0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, \"ABCDEFGH\")", () => test_ascii8(0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, "ABCDEFGH"));
  TEST("test_ascii8(0x54, 0x65, 0x73, 0x74, 0x00, 0x00, 0x00, 0x00, \"Test\")", () => test_ascii8(0x54, 0x65, 0x73, 0x74, 0x00, 0x00, 0x00, 0x00, "Test"));
  TEST("test_ascii8(0x54, 0x65, 0x73, 0x74, 0x00, 0x46, 0x6F, 0x6F, \"Test\")", () => test_ascii8(0x54, 0x65, 0x73, 0x74, 0x00, 0x46, 0x6F, 0x6F, "Test"));
  TEST("test_ascii8(0x00, 0x54, 0x65, 0x73, 0x74, 0x00, 0x00, 0x00, \"\")", () => test_ascii8(0x00, 0x54, 0x65, 0x73, 0x74, 0x00, 0x00, 0x00, ""));
  TEST("test_ascii8(0x31, 0x7E, 0x32, 0x7F, 0x33, 0x20, 0x34, 0x5E, \"1~2?3 4^\")", () => test_ascii8(0x31, 0x7E, 0x32, 0x7F, 0x33, 0x20, 0x34, 0x5E, "1~2?3 4^"));
  TEST("test_ascii8(0x54, 0x61, 0x62, 0x09, 0x31, 0x0D, 0x0E, 0x00, \"Tab?1??\")", () => test_ascii8(0x54, 0x61, 0x62, 0x09, 0x31, 0x0D, 0x0E, 0x00, "Tab?1??"));
  TEST("test_unicode4(0x0000, 0x0000, 0x0000, 0x0000, \"\")", () => test_unicode4(0x0000, 0x0000, 0x0000, 0x0000, ""));
  TEST("test_unicode4(0x0054, 0x0065, 0x0073, 0x0074, \"Test\")", () => test_unicode4(0x0054, 0x0065, 0x0073, 0x0074, "Test"));
  TEST("test_unicode4(0x0000, 0x0065, 0x0073, 0x0074, \"\")", () => test_unicode4(0x0000, 0x0065, 0x0073, 0x0074, ""));
  TEST("test_unicode4(0x00A9, 0x0031, 0x0032, 0x0033, U8(\"\\u00C2\\u00A9\\u0031\\u0032\\u0033\"))", () => test_unicode4(0x00A9, 0x0031, 0x0032, 0x0033, U8("\u00C2\u00A9\u0031\u0032\u0033")));
  TEST("test_unicode4(0x2260, 0x0020, 0x0040, 0x0040, U8(\"\\u00E2\\u0089\\u00A0 @@\"))", () => test_unicode4(0x2260, 0x0020, 0x0040, 0x0040, U8("\u00E2\u0089\u00A0 @@")));
  TEST("test_unicode4(0xD83D, 0xDEB6, 0x005F, 0x007A, U8(\"\\u00EF\\u00BF\\u00BD\\u00EF\\u00BF\\u00BD_z\"))", () => test_unicode4(0xD83D, 0xDEB6, 0x005F, 0x007A, U8("\u00EF\u00BF\u00BD\u00EF\u00BF\u00BD_z")));
  TEST("test_unicode4(0x0009, 0x003E, 0x000D, 0x000A, U8(\"\\u00EF\\u00BF\\u00BD>\\u00EF\\u00BF\\u00BD\\u00EF\\u00BF\\u00BD\"))", () => test_unicode4(0x0009, 0x003E, 0x000D, 0x000A, U8("\u00EF\u00BF\u00BD>\u00EF\u00BF\u00BD\u00EF\u00BF\u00BD")));
  TEST("test_random_text_between_sections", () => test_random_text_between_sections());
  TEST("test_comments", () => test_comments());
  TEST("test_comments_between_lines", () => test_comments_between_lines());
  TEST("test_display_string_comment_only", () => test_display_string_comment_only());
  TEST("test_display_string_comment_with_blank_line", () => test_display_string_comment_with_blank_line());
    }

}
