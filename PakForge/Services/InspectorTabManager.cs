using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using PakForge.Views.Models;

namespace PakForge.Services;

/// <summary>
/// Manages IDE-style Inspector tabs with VS Code-like preview slot reuse,
/// left-aligned pinned tabs, and smart neighbor activation on close.
/// </summary>
public sealed class InspectorTabManager
{
    public ObservableCollection<InspectorTabItem> Tabs { get; } = [];
    public InspectorTabItem? ActiveTab { get; private set; }

    public InspectorTabItem OpenOrActivate(VirtualFileItem file, bool asPreview, bool pin = false)
    {
        var existing = Tabs.FirstOrDefault(t =>
            t.FullPath.Equals(file.Path, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            if (!asPreview)
                existing.IsPreview = false;
            if (pin && !existing.IsPinned)
                SetPinned(existing, true);
            SetActive(existing);
            return existing;
        }

        // Reuse the existing unpinned preview tab when opening in preview mode
        if (asPreview && !pin)
        {
            var previewTab = Tabs.FirstOrDefault(t => t.IsPreview && !t.IsPinned);
            if (previewTab != null)
            {
                int idx = Tabs.IndexOf(previewTab);
                var replacement = new InspectorTabItem
                {
                    File = file,
                    IsPreview = true,
                    IsPinned = false
                };
                Tabs[idx] = replacement;
                SetActive(replacement);
                return replacement;
            }
        }

        var tab = new InspectorTabItem
        {
            File = file,
            IsPreview = asPreview && !pin,
            IsPinned = pin
        };

        if (pin)
        {
            int insertIdx = CountPinned();
            Tabs.Insert(insertIdx, tab);
        }
        else
        {
            Tabs.Add(tab);
        }

        SetActive(tab);
        return tab;
    }

    public void PromoteTab(InspectorTabItem tab)
    {
        if (tab.IsPreview)
            tab.IsPreview = false;
    }

    public void TogglePin(InspectorTabItem tab) => SetPinned(tab, !tab.IsPinned);

    public void SetPinned(InspectorTabItem tab, bool pinned)
    {
        int currentIndex = Tabs.IndexOf(tab);
        if (currentIndex < 0 || tab.IsPinned == pinned)
            return;

        tab.IsPinned = pinned;
        int pinnedCountExcludingSelf = Tabs.Count(t => !ReferenceEquals(t, tab) && t.IsPinned);
        int targetIndex = pinned ? pinnedCountExcludingSelf : pinnedCountExcludingSelf;

        if (currentIndex != targetIndex && targetIndex >= 0 && targetIndex < Tabs.Count)
            Tabs.Move(currentIndex, targetIndex);
    }

    public void SetActive(InspectorTabItem? tab)
    {
        if (ReferenceEquals(ActiveTab, tab))
            return;

        if (ActiveTab != null)
            ActiveTab.IsActive = false;

        ActiveTab = tab;
        if (ActiveTab != null)
            ActiveTab.IsActive = true;
    }

    public InspectorTabItem? CloseTab(InspectorTabItem tab, bool forcePinned = false)
    {
        if (tab.IsPinned && !forcePinned)
            return ActiveTab;

        int index = Tabs.IndexOf(tab);
        if (index < 0)
            return ActiveTab;

        bool wasActive = ReferenceEquals(ActiveTab, tab);
        tab.IsActive = false;
        Tabs.RemoveAt(index);

        if (Tabs.Count == 0)
        {
            ActiveTab = null;
            return null;
        }

        if (wasActive)
        {
            int nextIndex = Math.Min(index, Tabs.Count - 1);
            SetActive(Tabs[nextIndex]);
        }

        return ActiveTab;
    }

    public InspectorTabItem? CloseOtherTabs(InspectorTabItem keepTab)
    {
        var toRemove = Tabs.Where(t => !ReferenceEquals(t, keepTab) && !t.IsPinned).ToList();
        foreach (var t in toRemove)
        {
            t.IsActive = false;
            Tabs.Remove(t);
        }

        if (Tabs.Contains(keepTab))
            SetActive(keepTab);
        else
            SetActive(Tabs.FirstOrDefault());

        return ActiveTab;
    }

    public InspectorTabItem? CloseUnpinnedTabs()
    {
        var toRemove = Tabs.Where(t => !t.IsPinned).ToList();
        foreach (var t in toRemove)
        {
            t.IsActive = false;
            Tabs.Remove(t);
        }

        if (ActiveTab == null || !Tabs.Contains(ActiveTab))
            SetActive(Tabs.FirstOrDefault());

        return ActiveTab;
    }

    public void ClearAll()
    {
        foreach (var t in Tabs)
            t.IsActive = false;
        Tabs.Clear();
        ActiveTab = null;
    }

    private int CountPinned() => Tabs.Count(t => t.IsPinned);
}
