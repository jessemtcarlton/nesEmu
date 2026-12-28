using System.Net;
using NesCore.Display;
using Brand = NesCore.Branding.Theme;

namespace NesEmu;

/// <summary>
/// Selftests: a stand-in for retroachievements.org inside the process (nothing goes on the network). dorequest.php answers for a
/// login, a small set (three achievements, one leaderboard) and a session; badges and the user picture are generated PNGs (a 404
/// for "NoPic"). Use with <c>new RaApi("https://ra.selftest.invalid/dorequest.php", agent, handler)</c>.
/// </summary>
public sealed class FakeRaServer : HttpMessageHandler
{
    public const string Url = "https://ra.selftest.invalid/dorequest.php";

    /// <summary>Picture requests so far.</summary>
    public int ImageRequests;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Method == HttpMethod.Get)
        {
            Interlocked.Increment(ref ImageRequests);
            string path = request.RequestUri!.AbsolutePath;
            if (path.Contains("NoPic", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            bool avatar = path.Contains("/UserPic/", StringComparison.Ordinal), locked = path.Contains("_lock", StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png(avatar ? Brand.Magenta : locked ? Brand.Rim : Brand.Amber, avatar)) };
        }
        var form = (await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Split('&')
            .Select(kv => kv.Split('=', 2)).ToDictionary(kv => WebUtility.UrlDecode(kv[0]), kv => kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "");
        string json = form.GetValueOrDefault("r") switch
        {
            "login2" => $$"""{"Success":true,"User":"{{form.GetValueOrDefault("u")}}","Token":"SELFTEST","Score":1234,"SoftcoreScore":56}""",
            "achievementsets" => """
                {"Success":true,"GameId":4321,"Title":"Selftest Quest","ImageIconUrl":"https://media.retroachievements.org/Images/000001.png","RichPresencePatch":"",
                 "Sets":[{"Achievements":[
                   {"ID":9001,"Title":"First steps","Description":"Leave the starting room","Flags":3,"Points":5,"MemAddr":"0xH0010=1","BadgeName":"90001"},
                   {"ID":9002,"Title":"Treasure hunter","Description":"Open every chest in the first dungeon","Flags":3,"Points":10,"MemAddr":"0xH0010=2","BadgeName":"90002"},
                   {"ID":9003,"Title":"No damage","Description":"Beat the first boss without getting hit","Flags":3,"Points":25,"MemAddr":"0xH0010=3","BadgeName":"90003"}],
                  "Leaderboards":[{"ID":7001,"Title":"Speedrun","Description":"Fastest time to the credits","Mem":"STA:0xH0011=1::CAN:0xH0011=2::SUB:0xH0011=3::VAL:0xH0012","Format":"FRAMES"}]}]}
                """,
            "startsession" => """{"Success":true,"Unlocks":[{"ID":9001}],"HardcoreUnlocks":[{"ID":9001}]}""",
            _ => """{"Success":true}""",
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    /// <summary>A 64x64 square of one colour, with a cyan ring for the user picture.</summary>
    static byte[] Png(uint argb, bool ring)
    {
        var px = new uint[64 * 64];
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                double d = Math.Sqrt((x - 31.5) * (x - 31.5) + (y - 31.5) * (y - 31.5));
                px[y * 64 + x] = ring && Math.Abs(d - 22) <= 3 ? Brand.Cyan : argb;
            }
        using var ms = new MemoryStream();
        PngWriter.Write(ms, px, 64, 64);
        return ms.ToArray();
    }
}
