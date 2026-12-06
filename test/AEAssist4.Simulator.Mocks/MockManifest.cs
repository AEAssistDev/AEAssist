using Dalamud.Plugin.Internal.Types.Manifest;

namespace AEAssist4.Simulator.DalamudMock;

// IPluginManifest 的模拟实现。
public class MockManifest : IPluginManifest
{
    public Version AssemblyVersion => new(0, 0, 0, 1);
    public string Author => "Simulator";
    public bool CanUnloadAsync => true;
    public string Changelog => "";
    public int DalamudApiLevel => 15;
    public string Description => "AEAssist4 Simulator";
    public string DescriptionLoc => "";
    public string Dip17Channel => "";
    public long DownloadCount => 0;
    public string FeedbackMessage => "";
    public string IconUrl => "";
    public List<string> ImageUrls => [];
    public string InternalName => "AEAssist4";
    public bool IsAvailableForTesting => false;
    public bool IsTestingExclusive => false;
    public long LastUpdate => 0;
    public Version MinimumDalamudVersion => new(0, 0, 0, 0);
    public string Name => "AEAssist4";
    public string NameLoc => "";
    public string Punchline => "AEAssist4 Simulator";
    public string PunchlineLoc => "";
    public string RepoUrl => "";
    public bool SupportsProfiles => false;
    public List<string> Tags => [];
    public Version TestingAssemblyVersion => new(0, 0, 0, 0);
    public int? TestingDalamudApiLevel => null;
}
