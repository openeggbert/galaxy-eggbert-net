using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

namespace GalaxyEggbert.Web;

/// <summary>What the page's script (wwwroot/galaxy.js) does for the game.</summary>
internal static partial class Page
{
    public const string kModule = "galaxy";

    [JSImport("query", kModule)] internal static partial string Query();
    [JSImport("fetchArchive", kModule)] internal static partial void FetchArchive(string address);
    /// <summary>Waits until a file of the archive is here; false after the last one.</summary>
    [JSImport("moreFiles", kModule)] internal static partial Task<bool> MoreFiles();
    /// <summary>The next file that is here, "" when it is still on its way.</summary>
    [JSImport("arrivedName", kModule)] internal static partial string ArrivedName();
    [JSImport("takeArrived", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial byte[] TakeArrived();
    /// <summary>One file of the server's, sent for by the first question: "coming", "here" (once, for TakeFile) or "failed".</summary>
    [JSImport("fetchFile", kModule)] internal static partial string FetchFile(string address);
    [JSImport("takeFile", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial byte[] TakeFile(string address);
    [JSImport("waitForPlayer", kModule)] internal static partial Task WaitForPlayer();
    [JSImport("readPicture", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial byte[] ReadPicture(int width, int height);
    [JSImport("startAgain", kModule)] internal static partial void StartAgain();
    [JSImport("failed", kModule)] internal static partial void Failed(string text);

    [JSImport("openStore", kModule)] internal static partial Task OpenStore();
    [JSImport("storedNames", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    internal static partial string[] StoredNames();
    [JSImport("storedFile", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial byte[] StoredFile(string name);
    [JSImport("store", kModule)] internal static partial void Store(string name, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] data);
    [JSImport("unstore", kModule)] internal static partial void Unstore(string name);

    [JSImport("download", kModule)] internal static partial void Download(string name, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] data);
    [JSImport("chooseFiles", kModule)] internal static partial void ChooseFiles(string extension);
    /// <summary>A file that the player has chosen: its name, "" with none waiting, "*" after the last one.</summary>
    [JSImport("chosenName", kModule)] internal static partial string ChosenName();
    [JSImport("takeChosen", kModule)]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    internal static partial byte[] TakeChosen();

    [JSImport("tiltPresent", kModule)] internal static partial bool TiltPresent();
    [JSImport("tiltStart", kModule)] internal static partial void TiltStart();
    /// <summary>One axis of what the telephone feels, in the frame of its screen, in g; NaN before the first reading.</summary>
    [JSImport("tilt", kModule)] internal static partial double Tilt(int axis);
}
