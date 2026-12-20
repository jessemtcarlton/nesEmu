// NesTest ratest: the RetroAchievements runtime port (src/NesCore/Achievements/Rcheevos) against rcheevos's own unit-test
// vectors (translated from test/runtime/*.c and test/hash/test_rc_hash_rom.c), plus the NES memory map and the web client
// (against an in-process fake server; nothing leaves the machine).
//   NesTest ratest [--verbose]
#nullable disable
using NesCore.Achievements.Rcheevos;
using static NesTest.RaTestFramework;

namespace NesTest;

static class RaTest
{
    public static int Run(string[] args)
    {
        bool verbose = args.Contains("--verbose");
        Reset();

        (string name, Action suite)[] suites =
        {
            ("operand", RaTest_operand.test_operand),
            ("memref", RaTest_memref.test_memref),
            ("condition", RaTest_condition.test_condition),
            ("condset", RaTest_condset.test_condset),
            ("trigger", RaTest_trigger.test_trigger),
            ("value", RaTest_value.test_value),
            ("format", RaTest_format.test_format),
            ("lboard", RaTest_lboard.test_lboard),
            ("richpresence", RaTest_richpresence.test_richpresence),
            ("runtime", RaTest_runtime.test_runtime),
            ("hash", RaHashTest.Run),
            ("nesmemory", RaNesMemoryTest.Run),
            ("client", RaClientTest.Run),
        };

        foreach (var (name, suite) in suites)
        {
            int p0 = Passed, f0 = Failed;
            SUITE(name);
            try { suite(); }
            catch (Exception e) { TEST("<suite>", () => throw e); }
            Console.WriteLine($"  {name,-14} {Passed - p0,4} passed  {Failed - f0,3} failed");
        }

        foreach (var f in Failures.Take(verbose ? int.MaxValue : 60))
            Console.WriteLine("FAIL " + f);
        if (!verbose && Failures.Count > 60)
            Console.WriteLine($"... {Failures.Count - 60} more (use --verbose)");

        Console.WriteLine($"ratest: {Passed} passed, {Failed} failed");
        return Failed == 0 ? 0 : 1;
    }
}

/// <summary>test/hash/test_rc_hash_rom.c (NES/FDS cases) and the fill_image generator from test/hash/hash_data.c.</summary>
static class RaHashTest
{
    static void fill_image(Span<byte> image)
    {
        ulong size = (ulong)image.Length;
        int seed = unchecked((int)(size ^ (size >> 8) ^ ((size - 1) * 25387)));
        int count;
        byte value;
        int p = 0;

        while (size > 0)
        {
            switch (seed & 0xFF)
            {
                case 0:
                    count = (int)(((seed >> 8) & 0x3F) & ~(long)(size & 0x0F));
                    if (count == 0)
                        count = 1;
                    value = 0;
                    break;
                case 1: count = ((seed >> 8) & 0x07) + 1; value = (byte)((seed >> 16) & 0xFF); break;
                case 2: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0xFF); break;
                case 3: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0xA5); break;
                case 4: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0xC3); break;
                case 5: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0x96); break;
                case 6: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0x78); break;
                case 7: count = ((seed >> 8) & 0x03) + 1; value = (byte)(((seed >> 16) & 0xFF) ^ 0x78); break;
                default: count = 1; value = (byte)(((seed >> 8) ^ (seed >> 16)) & 0xFF); break;
            }

            do
            {
                image[p++] = value;
                --size;
            } while (size != 0 && --count != 0);

            /* state mutation from psuedo-random number generator */
            seed = unchecked(seed * 0x41C64E6D + 12345) & 0x7FFFFFFF;
        }
    }

    static byte[] generate_nes_file(int kb, bool with_header)
    {
        int size_needed = kb * 1024 + (with_header ? 16 : 0);
        var image = new byte[size_needed];
        if (with_header)
        {
            image[0] = (byte)'N'; image[1] = (byte)'E'; image[2] = (byte)'S'; image[3] = 0x1A;
            image[4] = (byte)(kb / 16);
            fill_image(image.AsSpan(16));
        }
        else
            fill_image(image);
        return image;
    }

    static byte[] generate_fds_file(int sides, bool with_header)
    {
        int size_needed = sides * 65500 + (with_header ? 16 : 0);
        var image = new byte[size_needed];
        if (with_header)
        {
            image[0] = (byte)'F'; image[1] = (byte)'D'; image[2] = (byte)'S'; image[3] = 0x1A;
            image[4] = (byte)sides;
            fill_image(image.AsSpan(16));
        }
        else
            fill_image(image);
        return image;
    }

    static void Check(string name, byte[] image, string expected, int expected_size)
    {
        TEST(name, () =>
        {
            ASSERT_STR_EQUALS(rc.rc_hash_nes(image), expected);
            ASSERT_NUM_EQUALS(image.Length, expected_size);
        });
    }

    public static void Run()
    {
        Check("test_hash_nes_32k", generate_nes_file(32, false), "6a2305a2b6675a97ff792709be1ca857", 32768);
        Check("test_hash_nes_32k_with_header", generate_nes_file(32, true), "6a2305a2b6675a97ff792709be1ca857", 32768 + 16);
        Check("test_hash_nes_256k", generate_nes_file(256, false), "545d527301b8ae148153988d6c4fcb84", 262144);
        Check("test_hash_fds_two_sides", generate_fds_file(2, false), "fd770d4d34c00760fabda6ad294a8f0b", 65500 * 2);
        Check("test_hash_fds_two_sides_with_header", generate_fds_file(2, true), "fd770d4d34c00760fabda6ad294a8f0b", 65500 * 2 + 16);
        // a header-only image is hashed whole (the header is skipped only when data follows it)
        TEST("header_only", () =>
        {
            var hdr = new byte[] { (byte)'N', (byte)'E', (byte)'S', 0x1A, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            ASSERT_STR_EQUALS(rc.rc_hash_nes(hdr), Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(hdr)));
        });
        // Game Boy / Color: the whole file is hashed as is (no header to skip), console ids 4 and 6, the Color's map adds banks 2-7
        TEST("game_boy_full_file", () =>
        {
            var gb = new byte[128 * 1024];
            fill_image(gb);
            string md5 = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(gb));
            ASSERT_STR_EQUALS(NesCore.Achievements.AchievementSession.GameHash(gb, NesCore.Systems.ConsoleSystem.GameBoy), md5);
            ASSERT_STR_EQUALS(NesCore.Achievements.AchievementSession.GameHash(gb, NesCore.Systems.ConsoleSystem.GameBoyColor), md5);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.ConsoleId(NesCore.Systems.ConsoleSystem.GameBoy), 4);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.ConsoleId(NesCore.Systems.ConsoleSystem.GameBoyColor), 6);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.MemoryMapSize(NesCore.Systems.ConsoleSystem.GameBoy), 0x10000);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.MemoryMapSize(NesCore.Systems.ConsoleSystem.GameBoyColor), 0x16000);
        });
        // Super NES (console 3): MD5 of the ROM, a 512-byte copier header (file size 512 past a multiple of 8 KB) skipped; GBA
        // (console 5): MD5 of the whole file (docs.retroachievements.org, "Game Identification"). Maps: SNES WRAM + cartridge RAM,
        // GBA IWRAM 32 KB + EWRAM 256 KB + save RAM 64 KB.
        TEST("super_nes_copier_header", () =>
        {
            var rom = new byte[256 * 1024];
            fill_image(rom);
            string md5 = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(rom));
            var headered = new byte[rom.Length + 512];
            rom.CopyTo(headered, 512);
            ASSERT_STR_EQUALS(NesCore.Achievements.AchievementSession.GameHash(rom, NesCore.Systems.ConsoleSystem.SuperNes), md5);
            ASSERT_STR_EQUALS(NesCore.Achievements.AchievementSession.GameHash(headered, NesCore.Systems.ConsoleSystem.SuperNes), md5);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.ConsoleId(NesCore.Systems.ConsoleSystem.SuperNes), 3);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.MemoryMapSize(NesCore.Systems.ConsoleSystem.SuperNes), 0x40000);
        });
        TEST("game_boy_advance_full_file", () =>
        {
            var rom = new byte[512 * 1024 + 512]; // an odd size is hashed whole too: the GBA has no header to skip
            fill_image(rom);
            string md5 = Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(rom));
            ASSERT_STR_EQUALS(NesCore.Achievements.AchievementSession.GameHash(rom, NesCore.Systems.ConsoleSystem.GameBoyAdvance), md5);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.ConsoleId(NesCore.Systems.ConsoleSystem.GameBoyAdvance), 5);
            ASSERT_NUM_EQUALS(NesCore.Achievements.AchievementSession.MemoryMapSize(NesCore.Systems.ConsoleSystem.GameBoyAdvance), 0x58000);
        });
    }
}
