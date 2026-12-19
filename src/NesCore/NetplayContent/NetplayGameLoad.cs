namespace NesCore.NetplayContent;

/// <summary>
/// What a netplay joiner loads to play the host's game (<see cref="INetplayGameProvider.Load"/>): the verified image (SHA-256 equal
/// to the host's) and where it came from. <see cref="Ephemeral"/> games live for the session only: the front end writes nothing for
/// them (no battery save, disk save, recent file, library entry, thumbnail or achievement data) and closes them when the session ends.
/// </summary>
public sealed class NetplayGameLoad
{
    public required NetplayGameOffer Offer { get; init; }
    /// <summary>The image to run, header included, patch applied; its SHA-256 is the offer's <see cref="NetplayGameOffer.ImageSha256"/>.</summary>
    public required byte[] Image { get; init; }
    /// <summary>The joiner's own file the game was found in, or null (received from the host, or the game already loaded).</summary>
    public NetplayMatch? Base { get; init; }
    /// <summary>The patch received from the host (already applied to <see cref="Image"/>), or null.</summary>
    public byte[]? Patch { get; init; }
    /// <summary>The user chose to keep the received patch (the front end stores it in its own data folder, never next to the ROM).</summary>
    public bool KeepPatch { get; init; }
    /// <summary>The whole game came from the host (held in memory only).</summary>
    public bool Received { get; init; }

    /// <summary>Received from the host, or patched with a patch the user did not keep: nothing about it is written anywhere.</summary>
    public bool Ephemeral => Received || (Patch != null && !KeepPatch);

    /// <summary>File name to keep the patch under (the host's name made safe, with the format's extension).</summary>
    public string PatchFileName
    {
        get
        {
            var p = Offer.Patch;
            if (p == null) return "patch.ips";
            string stem = Path.GetFileNameWithoutExtension(p.Name);
            return (stem.Length > 0 ? stem : "patch") + p.Extension;
        }
    }
}
