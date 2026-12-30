using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace FrontDesk.Helpers;

/// <summary>
/// Helper navigasi keyboard standar WinUI 3 untuk dialog pencarian & multi-tab SelectorBar
/// tanpa manipulasi visual tree.
/// </summary>
public static class DialogKeyboardHelper
{
    public static void WireSearchBoxToList(
        TextBox searchBox,
        ListView listView,
        Func<Task>? onSearchEnter = null,
        Action? onCommitSelection = null)
    {
        string lastSearched = "__UNSET__";

        searchBox.PreviewKeyDown += async (_, e) =>
        {
            int count = listView.Items.Count;
            if (e.Key == VirtualKey.Down && count > 0)
            {
                e.Handled = true;
                listView.SelectedIndex = Math.Min(count - 1, listView.SelectedIndex + 1);
                if (listView.SelectedItem is not null)
                    listView.ScrollIntoView(listView.SelectedItem);
            }
            else if (e.Key == VirtualKey.Up && count > 0)
            {
                e.Handled = true;
                listView.SelectedIndex = Math.Max(0, listView.SelectedIndex - 1);
                if (listView.SelectedItem is not null)
                    listView.ScrollIntoView(listView.SelectedItem);
            }
            else if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                string cur = searchBox.Text?.Trim() ?? string.Empty;
                if (onSearchEnter is not null)
                {
                    if (cur == lastSearched && listView.SelectedIndex >= 0 && onCommitSelection is not null)
                    {
                        onCommitSelection();
                        return;
                    }
                    await onSearchEnter();
                    lastSearched = cur;
                }
                else if (listView.SelectedIndex >= 0 && onCommitSelection is not null)
                {
                    onCommitSelection();
                }
            }
        };

        listView.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && listView.SelectedIndex >= 0 && onCommitSelection is not null)
            {
                e.Handled = true;
                onCommitSelection();
            }
        };
    }

    public static void WireSelectorBarShortcuts(
        UIElement owner,
        SelectorBar selectorBar,
        IReadOnlyList<UIElement> tabPanels,
        bool enableFunctionKeysF1ToF5 = false)
    {
        void SyncPanels()
        {
            int idx = selectorBar.SelectedItem is not null
                ? selectorBar.Items.IndexOf(selectorBar.SelectedItem)
                : 0;
            if (idx < 0) idx = 0;

            for (int i = 0; i < tabPanels.Count; i++)
                tabPanels[i].Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
        }

        selectorBar.SelectionChanged += (_, _) => SyncPanels();
        SyncPanels();

        owner.PreviewKeyDown += (_, e) =>
        {
            int count = selectorBar.Items.Count;
            if (count <= 1) return;

            var ctrlState = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
            bool ctrlDown = (ctrlState & CoreVirtualKeyStates.Down) != 0;
            if (ctrlDown && e.Key == VirtualKey.Tab)
            {
                int cur = selectorBar.SelectedItem is not null ? selectorBar.Items.IndexOf(selectorBar.SelectedItem) : 0;
                selectorBar.SelectedItem = selectorBar.Items[(cur + 1) % count];
                e.Handled = true;
                return;
            }

            if (enableFunctionKeysF1ToF5)
            {
                int fIdx = e.Key switch
                {
                    VirtualKey.F1 => 0,
                    VirtualKey.F2 => 1,
                    VirtualKey.F3 => 2,
                    VirtualKey.F4 => 3,
                    VirtualKey.F5 => 4,
                    _ => -1
                };
                if (fIdx >= 0 && fIdx < count)
                {
                    selectorBar.SelectedItem = selectorBar.Items[fIdx];
                    e.Handled = true;
                }
            }
        };
    }
}

