using ScreenTimeTracker.Services;

namespace ScreenTimeTracker.Tests;

[TestClass]
public sealed class UpdateCheckerTests
{
    private static string Release(string tag, string host = "github.com", bool draft = false, string checksums = "SHA256SUMS.txt")
    {
        string url = $"https://{host}/snilend/Chrona/releases/download/{tag}/";
        return $$"""
            {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"assets":[
             {"name":"Chrona-Setup-x64.exe","browser_download_url":"{{url}}Chrona-Setup-x64.exe"},
             {"name":"{{checksums}}","browser_download_url":"{{url}}{{checksums}}"}]}
            """;
    }

    private static AppRelease? Find(params string[] releases) =>
        UpdateChecker.FindUpdate($"[{string.Join(',', releases)}]", "1.8.0-preview.8");

    [TestMethod]
    public void PicksTheNewestReleaseByVersionNotOrder()
    {
        Assert.AreEqual("1.8.0-preview.10", Find(Release("v1.8.0-preview.9"), Release("v1.8.0-preview.10"), Release("v1.8.0-preview.7"))!.Version);
        Assert.AreEqual("1.8.0", Find(Release("v1.8.0"), Release("v1.8.0-preview.99"))!.Version);
    }

    [TestMethod]
    public void IgnoresSameOlderDraftIncompleteAndForeignReleases()
    {
        Assert.IsNull(Find(Release("v1.8.0-preview.8"), Release("v1.7.9")));
        Assert.IsNull(Find(Release("v2.0.0", draft: true), Release("v2.0.1", checksums: "notes.txt"),
            Release("v2.0.2", host: "example.com"), Release("nightly")));
    }

    [TestMethod]
    public void ReadsOnlyTheInstallerChecksum()
    {
        string hash = new('a', 64);
        Assert.AreEqual(hash, UpdateChecker.ExpectedHash($"{new string('b', 64)}  other.exe\r\n{hash}  dist/Chrona-Setup-x64.exe\r\n"));
        Assert.IsNull(UpdateChecker.ExpectedHash($"{hash}  other.exe"));
    }
}
