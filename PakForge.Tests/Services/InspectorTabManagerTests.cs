using PakForge.Views.Models;
using PakForge.Services;

namespace PakForge.Tests.Services;

public sealed class InspectorTabManagerTests
{
    [Fact]
    public void OpenOrActivate_PreviewModeReusesSinglePreviewSlot()
    {
        var mgr = new InspectorTabManager();
        var a = MakeFile("Game/A.uasset");
        var b = MakeFile("Game/B.uasset");

        var tabA = mgr.OpenOrActivate(a, asPreview: true);
        Assert.Single(mgr.Tabs);
        Assert.True(tabA.IsPreview);
        Assert.True(tabA.IsActive);

        var tabB = mgr.OpenOrActivate(b, asPreview: true);
        Assert.Single(mgr.Tabs);
        Assert.Equal("B.uasset", mgr.Tabs[0].Title);
        Assert.Same(tabB, mgr.ActiveTab);
    }

    [Fact]
    public void OpenOrActivate_KeptAndDeduplicatedTabsWorkCleanly()
    {
        var mgr = new InspectorTabManager();
        var a = MakeFile("Game/A.uasset");
        var b = MakeFile("Game/B.uasset");

        var tabA = mgr.OpenOrActivate(a, asPreview: false);
        var tabB = mgr.OpenOrActivate(b, asPreview: true);

        Assert.Equal(2, mgr.Tabs.Count);
        Assert.False(tabA.IsPreview);
        Assert.True(tabB.IsPreview);
        Assert.Same(tabB, mgr.ActiveTab);

        // Re-opening A promotes/activates existing tab without duplicating
        var tabA2 = mgr.OpenOrActivate(a, asPreview: false);
        Assert.Equal(2, mgr.Tabs.Count);
        Assert.Same(tabA, tabA2);
        Assert.Same(tabA, mgr.ActiveTab);
        Assert.False(tabB.IsActive);
    }

    [Fact]
    public void Pinning_MovesTabToLeftAndProtectsFromBulkClose()
    {
        var mgr = new InspectorTabManager();
        var a = MakeFile("Game/A.uasset");
        var b = MakeFile("Game/B.uasset");
        var c = MakeFile("Game/C.uasset");

        var tabA = mgr.OpenOrActivate(a, asPreview: false);
        var tabB = mgr.OpenOrActivate(b, asPreview: false);
        var tabC = mgr.OpenOrActivate(c, asPreview: true);

        // Pin C -> moves to index 0 and clears IsPreview
        mgr.TogglePin(tabC);
        Assert.True(tabC.IsPinned);
        Assert.False(tabC.IsPreview);
        Assert.Same(tabC, mgr.Tabs[0]);

        // Normal CloseTab ignores pinned tabs
        mgr.CloseTab(tabC);
        Assert.Equal(3, mgr.Tabs.Count);

        // CloseUnpinnedTabs removes A and B, keeps pinned C
        var active = mgr.CloseUnpinnedTabs();
        Assert.Single(mgr.Tabs);
        Assert.Same(tabC, mgr.Tabs[0]);
        Assert.Same(tabC, active);

        // Unpin C -> now closable
        mgr.TogglePin(tabC);
        Assert.False(tabC.IsPinned);
        Assert.Null(mgr.CloseTab(tabC));
        Assert.Empty(mgr.Tabs);
    }

    [Fact]
    public void CloseTab_ActivatesNearestNeighbor()
    {
        var mgr = new InspectorTabManager();
        var tabA = mgr.OpenOrActivate(MakeFile("Game/A.uasset"), asPreview: false);
        var tabB = mgr.OpenOrActivate(MakeFile("Game/B.uasset"), asPreview: false);
        var tabC = mgr.OpenOrActivate(MakeFile("Game/C.uasset"), asPreview: false);

        mgr.SetActive(tabB);
        var next = mgr.CloseTab(tabB);

        Assert.Equal(2, mgr.Tabs.Count);
        Assert.Same(tabC, next);
        Assert.True(tabC.IsActive);

        // Closing rightmost tab falls back to previous tab (A)
        next = mgr.CloseTab(tabC);
        Assert.Same(tabA, next);
        Assert.True(tabA.IsActive);
    }

    private static VirtualFileItem MakeFile(string path) => new()
    {
        Path = path,
        Name = System.IO.Path.GetFileName(path),
        DirectoryPath = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty,
        Extension = System.IO.Path.GetExtension(path),
        Size = 512,
        ArchiveName = "pakchunk0-Windows.pak",
        IsEncrypted = false
    };
}
