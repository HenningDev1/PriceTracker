using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PriceTracker.Wishlists.Models;
using PriceTracker.Wishlists.Services;
using PriceTracker.Wishlists.ViewModels;
using PriceTracker.Wishlists.Views;
using Xunit;

namespace PriceTracker.Tests;

public sealed class UiTests
{
    private static Window Show(params WishEntry[] entries)
    {
        WishlistStore.Book.Lists.Clear();
        WishlistStore.Book.Lists.Add(new Wishlist { Name = "UI", Entries = [.. entries] });
        var window = new Window { Content = new WishlistsView { DataContext = new WishlistsViewModel() }, Width = 1200, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static WishlistsViewModel Hub(Window w) => (WishlistsViewModel)((Control)w.Content!).DataContext!;

    private static WishEntry Product(string name) => new()
    {
        Kind = EntryKind.Product,
        Name = name,
        GeizhalsId = "1",
        Price = new PriceSnapshot { Price = 10, Shipping = 0, Shop = "S", ShopUrl = "https://geizhals.de/redir/x" },
    };

    [AvaloniaFact]
    public void Each_more_menu_acts_on_its_own_item()
    {
        var window = Show(Product("First"), Product("Second"));
        var buttons = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Flyout is MenuFlyout && b.DataContext is EntryViewModel { IsProduct: true } && b.IsEffectivelyVisible)
            .ToList();
        Assert.Equal(2, buttons.Count);

        foreach (var button in buttons)
        {
            var flyout = (MenuFlyout)button.Flyout!;
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var item = flyout.Items.OfType<MenuItem>().First();
            Assert.Same(button.DataContext, item.DataContext);
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Long_names_wrap_inside_the_row_and_keep_their_start()
    {
        const string name = "Apple MacBook Neo, Citrus, A18 Pro, 8GB RAM, 256GB SSD, DE [2026] – with an extra long tail so it needs two lines";
        var item = Product(name);
        item.Priority = 2;
        var window = Show(item);
        window.Width = 900;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var text = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == name && t.IsEffectivelyVisible);
        var card = text.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("itemCard"));
        var textRect = new Avalonia.Rect(text.TranslatePoint(default, card)!.Value, text.Bounds.Size);
        Assert.True(textRect.Right <= card.Bounds.Width, $"name ends at {textRect.Right}, card is {card.Bounds.Width}");
        Assert.True(text.TextLayout.TextLines.Count is 2, $"{text.TextLayout.TextLines.Count} lines");
        Assert.Equal(0, text.TextLayout.TextLines[0].FirstTextSourceIndex);
        window.Close();
    }

    [AvaloniaFact]
    public void Ranking_numbers_items_and_dragging_reorders_them()
    {
        var window = Show(Product("A"), Product("B"), Product("C"));
        var list = Hub(window).CurrentList!;
        Assert.Equal(0, list.Entries[0].Rank); // off by default

        list.ToggleRankingCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([1, 2, 3], list.Entries.Select(e => e.Rank));
        Assert.True(list.Entries[0].IsGold);

        // Drag "A" (#1) below "C"
        var handles = window.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("rankHandle") && b.IsEffectivelyVisible).ToList();
        var first = handles.Single(h => h.DataContext == list.Entries[0]);
        var start = first.TranslatePoint(new Point(16, 16), window)!.Value;
        var lastCard = handles.Single(h => h.DataContext == list.Entries[2]);
        var end = lastCard.TranslatePoint(new Point(16, 40), window)!.Value;

        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        for (int i = 1; i <= 10; i++)
        {
            window.MouseMove(start + (end - start) * (i / 10.0));
            Dispatcher.UIThread.RunJobs();
        }
        window.MouseUp(end, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["B", "C", "A"], list.Entries.Select(e => e.Name));
        Assert.Equal(["B", "C", "A"], list.Model.Entries.Select(e => e.Name));
        Assert.Equal(3, list.Entries.Single(e => e.Name == "A").Rank);
        Assert.DoesNotContain(list.Entries, e => e.IsDragging);

        list.ToggleRankingCommand.Execute(null);
        Assert.All(list.Entries, e => Assert.Equal(0, e.Rank));
        window.Close();
    }

    [AvaloniaFact]
    public void Folders_open_and_close()
    {
        var folder = new WishEntry { Kind = EntryKind.Folder, Name = "F", IsExpanded = false, Children = [Product("A"), Product("B")] };
        var window = Show(folder);
        var vm = Hub(window).CurrentList!.Entries[0];
        Assert.False(vm.IsExpanded);
        vm.ToggleExpandedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.IsExpanded);
        var visibleNames = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("A", visibleNames);
        Assert.Contains("B", visibleNames);
        window.Close();
    }
}
