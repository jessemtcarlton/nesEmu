namespace NesEmu;

// STUB — the UI agent replaces this with the real frontend.
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Form { Text = "NesEmu" });
    }
}
