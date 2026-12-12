using AIUpdater.Automation;
using AIUpdater.Bootstrap;
using AIUpdater.Models;
using AIUpdater.ViewModels;
using AIUpdater.Views;
using KeepShell.Bootstrap;
using KeepShell.Testing;
using KeepShell.ViewModels;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AIUpdater.InterfaceChecks;

internal static partial class Program
{
    private static void CheckGalleryArguments()
    {
        var request = GalleryHost.ParseArguments(["--themes", "light,aiupdater-dark,dark", "--pages", "updates,discovery,appearance"]);
        Check(request.Themes.SequenceEqual(["light", AppThemes.Key, "dark"]) &&
            request.Pages.SequenceEqual(["updates", "discovery", "appearance"]) &&
            GalleryHost.ParseArguments([]).Pages.Contains(SectionKey.Discovery),
            "Gallery dropped a requested theme or page before startup");
        foreach (var option in new[] { "--themes", "--pages" })
        {
            try
            {
                GalleryHost.ParseArguments([option, "not-registered"]);
                throw new InvalidOperationException($"Gallery silently accepted {option} not-registered");
            }
            catch (ArgumentException exception) when (exception.Message.Contains("not-registered")) { }
        }
    }

    private static void CheckAppearance(VisualTestHost host, MainWindow window, ShellViewModel shell, ISettingsStore settings)
    {
        using var suppression = KeepShell.Views.ThemeTransitionOverlay.Suppress();
        shell.Navigate(SectionKey.Updates);
        host.Settle();
        var card = Descendants<StageCardView>(window).First(item =>
            item.IsVisible && item.DataContext is StageCardViewModel { Stage.IsDisabled: false });
        var target = (TextBlock)card.FindName("AvailableVersionText");
        ((StageCardViewModel)card.DataContext).Stage.SetCheckResult("AVAILABLE", "1.0", "2.0");
        shell.Navigate(SectionKey.Settings);
        shell.SettingsPage.Sections.Restore(SettingsViewModel.AppearanceKey);
        host.Settle();
        var view = Descendants<SettingsView>(window).Single();
        var picker = Descendants<ListBox>((FrameworkElement)view.FindName("ThemePicker")).Single();
        var toggle = (CheckBox)view.FindName("NotificationsToggle");
        Check(picker.IsVisible && toggle.IsVisible && toggle.IsChecked == true, "Missing theme picker or default notifications");
        foreach (var theme in new[] { ThemeManager.DefaultLight, ThemeManager.DefaultDark })
        {
            picker.SetCurrentValue(Selector.SelectedValueProperty, theme.Key);
            host.Settle();
            Check(ThemeManager.Current == theme && settings.GetStringValue(ThemeManager.SettingsKeyName) == theme.Key,
                $"Theme {theme.Key} was not applied and persisted");
            Check(window.Background == Application.Current.FindResource("Bg.Base"), "Theme did not reach the live window");
            Check(target.Foreground == Application.Current.FindResource("State.WarningText"),
                $"The available version retained a different palette in {theme.Key}");
        }

        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        Check(!new ShellPreferences(settings).EnableToastNotifications, "Disabled notifications were not saved");
        shell.SettingsPage.ResetAppearanceCommand.Execute(null);
        host.Settle();
        Check(ThemeManager.Current?.Key == AppThemes.Key && (string?)picker.SelectedValue == AppThemes.Key &&
            settings.GetStringValue(ThemeManager.SettingsKeyName) == AppThemes.Key && toggle.IsChecked == true,
            "Reset did not restore the original appearance and notifications");
        Console.WriteLine("PASS: live theme selection, saved notifications, reset and strict gallery selection");
    }

    private static void CheckOperationNotifications(ShellViewModel shell, UpdateStage stage)
    {
        var added = new List<ToastViewModel>();
        void Observe(object? sender, NotifyCollectionChangedEventArgs args)
        {
            if (args.Action == NotifyCollectionChangedAction.Add) added.AddRange(args.NewItems!.Cast<ToastViewModel>());
        }
        var independent = shell.Toasts.Show("Проверка сохранения настроек");
        shell.Toasts.Toasts.CollectionChanged += Observe;
        try
        {
            foreach (var enabled in new[] { false, true })
            {
                shell.Preferences.EnableToastNotifications = enabled;
                if (!enabled)
                    Check(shell.Toasts.Toasts.SequenceEqual([independent]), "Disabling results dismissed unrelated messages or left a stale result");
                Await(shell.Updates.RunUpdaterAsync(stage, "Update", true));
                Check(stage.Status == "Ошибка проверки" && shell.Updates.OverallStatusText.Contains("Ошибок проверки: 1"),
                    "Check completion overwrote its failure result");
                Check(added.Count == (enabled ? 1 : 0), "Notification setting ignored or duplicate result shown");
            }
            var first = added.Single();
            var nextRun = shell.Updates.RunUpdaterAsync(stage, "Update", true);
            Check(!shell.Toasts.Toasts.Contains(first), "A stale result covers the next operation");
            Await(nextRun);
            Check(added.Count == 2, "A new result was suppressed or duplicated");
            var toast = added.Last();
            Check(toast is { Severity: StatusSeverity.Error, HasAction: true }, "Failure has no notification action");
            toast.ActionCommand!.Execute(null);
            Check(shell.Selected?.Key == SectionKey.Logs, "Notification did not open the operation log");
        }
        finally
        {
            shell.Toasts.Toasts.CollectionChanged -= Observe;
            shell.Toasts.DismissCommand.Execute(independent);
        }
    }

    private sealed class PressedCheckBox : CheckBox
    {
        public void Press() => IsPressed = true;
    }

    private static void CheckStyles(string output)
    {
        foreach (var type in new[] { typeof(Button), typeof(CheckBox), typeof(TextBox), typeof(ComboBox), typeof(ComboBoxItem), typeof(ToolTip), typeof(ContextMenu), typeof(MenuItem), typeof(Separator), typeof(GridSplitter), typeof(TabControl), typeof(TabItem), typeof(ListBox), typeof(ListBoxItem), typeof(ScrollViewer), typeof(ScrollBar), typeof(ProgressBar) })
        {
            var style = Application.Current.TryFindResource(type) as Style;
            Check(style is not null, $"Missing KeepShell style: {type.Name}");
        }

        Check(KeepShell.Bootstrap.ThemeManager.Current is { Key: "aiupdater-dark", IsDark: true }, "Custom KeepShell theme was not initialized");
        var basePalette = new ResourceDictionary { Source = new("pack://application:,,,/KeepShell;component/Resources/Themes/Dark.xaml") };
        var appPalette = new ResourceDictionary { Source = new("pack://application:,,,/AIUpdater;component/Resources/Themes/DarkGreen.xaml") };
        var missing = basePalette.Keys.Cast<object>().Where(key => !appPalette.Contains(key)).ToArray();
        Check(missing.Length == 0, $"Custom palette is missing KeepShell tokens: {string.Join(", ", missing)}");

        var samples = new StackPanel();
        var boxes = new[]
        {
            new CheckBox { Content = "Не выбрано", IsChecked = false },
            new CheckBox { Content = "Выбрано", IsChecked = true },
            new CheckBox { Content = "Недоступно", IsEnabled = false },
            new CheckBox { Content = "Выбрано, недоступно", IsChecked = true, IsEnabled = false },
            new CheckBox { Content = "Частично выбрано", IsThreeState = true, IsChecked = null },
        };

        foreach (var box in boxes)
        {
            box.Padding = new(8);
            samples.Children.Add(box);
        }

        var pressed = new PressedCheckBox { Style = (Style)Application.Current.FindResource("CheckBox.Default"), Content = "Нажатие", IsChecked = true };
        samples.Children.Add(pressed);
        pressed.Press();
        var text = new TextBox { IsReadOnly = true, Text = "Тёмное текстовое поле с выделением и меню копирования", Padding = new(10), Margin = new(0, 12, 0, 0) };
        samples.Children.Add(text);
        var gallery = new Border { Background = (Brush)Application.Current.FindResource("Bg.Base"), Padding = new(20), Child = samples };
        Render(gallery, Path.Combine(output, "checkbox-states.png"), 560, 300);
        var emptyBorder = (Border)boxes[0].Template.FindName("Box", boxes[0]);
        var checkedBorder = (Border)boxes[1].Template.FindName("Box", boxes[1]);
        Check(emptyBorder.Background == Application.Current.FindResource("Bg.Surface"), "Unchecked checkbox has a light background");
        Check(checkedBorder.Background == Application.Current.FindResource("Accent.Primary"), "Checked checkbox has no accent fill");
        Check(((UIElement)boxes[1].Template.FindName("CheckMark", boxes[1])).Visibility == Visibility.Visible, "Checked glyph is missing");
        Check(boxes[2].Opacity < boxes[0].Opacity, "Disabled checkbox looks active");
        var partial = boxes[4];
        var line = (Border)partial.Template.FindName("PartialMark", partial);
        var tick = (System.Windows.Shapes.Path)boxes[1].Template.FindName("CheckMark", boxes[1]);
        Check(line is { Visibility: Visibility.Visible } && line.Background == Application.Current.FindResource("Fg.OnAccent") && tick.Stroke == line.Background,
            "The indeterminate glyph and the check mark must use the dark foreground on green");
        Check(((UIElement)partial.Template.FindName("CheckMark", partial)).Visibility == Visibility.Collapsed
            && boxes.Take(4).All(box => ((UIElement)box.Template.FindName("PartialMark", box)).Visibility == Visibility.Collapsed),
            "Partial selection looks like a binary checkbox");
        Check(((Border)pressed.Template.FindName("Box", pressed)).RenderTransform.Value.M11 < 1d, "Pressed state was lost");
        foreach (var (property, resource) in new[] { (UIElement.IsMouseOverProperty, "Accent.Text"), (UIElement.IsKeyboardFocusWithinProperty, "Accent.Focus") })
        {
            var trigger = partial.Template.Triggers.OfType<Trigger>().Single(item => item.Property == property);
            var setter = trigger.Setters.OfType<Setter>().Single(item => item.TargetName == "Box" && item.Property == Border.BorderBrushProperty);
            Check(((DynamicResourceExtension)setter.Value).ResourceKey.Equals(resource)
                && Application.Current.FindResource(resource) is SolidColorBrush, "Missing checkbox hover or focus cue");
        }
        var triState = (IToggleProvider)new CheckBoxAutomationPeer(partial).GetPattern(PatternInterface.Toggle)!;
        Check(triState.ToggleState == System.Windows.Automation.ToggleState.Indeterminate, "Accessibility state did not match partial selection");
        triState.Toggle();
        Check(partial.IsChecked == false, "Indeterminate checkbox did not toggle off");
        var toggle = (IToggleProvider)new CheckBoxAutomationPeer(boxes[0]).GetPattern(PatternInterface.Toggle)!;
        toggle.Toggle();
        Check(boxes[0].IsChecked == true, "Custom checkbox broke the standard toggle action");
        text.SelectAll();
        Check(text.ContextMenu is { Items.Count: 2 }, "Text menu fell back to system commands");
        var textMenu = text.ContextMenu!;
        textMenu.PlacementTarget = text;
        textMenu.ApplyTemplate();
        textMenu.Measure(new(260, 120));
        textMenu.Arrange(new(0, 0, 260, 120));
        textMenu.UpdateLayout();
        Check(((MenuItem)textMenu.Items[0]).CommandTarget == text, "Copy command is not bound to the text field");
        Render(textMenu, Path.Combine(output, "text-menu.png"), 260, 90);
        var tooltip = new ToolTip { Content = "Причина последней проверки. Подсказка использует ту же тёмную палитру." };
        Render(tooltip, Path.Combine(output, "tooltip.png"), 350, 70);
        var changelog = new ChangelogFixture([]);
        var list = (ListBox)changelog.FindName("ComponentList");
        System.Windows.Data.BindingOperations.ClearBinding(list, Selector.SelectedItemProperty);
        list.ItemsSource = new[] { new { Name = "ChatGPT / Codex" }, new { Name = "Claude Code" }, new { Name = "Antigravity CLI" } };
        list.SelectedIndex = 0;
        ((TextBox)changelog.FindName("ChangelogTextBox")).Text = "Пример содержимого окна «Что нового».\nПроверка тёмных рамок, списка, выделения и полосы прокрутки.";
        Render((FrameworkElement)changelog.Content, Path.Combine(output, "changelog.png"), 920, 600);
        Check(Descendants<ListBoxItem>(list).All(item => item.Template is not null), "Changelog rows lost their template");
        Render((FrameworkElement)changelog.Content, Path.Combine(output, "changelog-wide.png"), 1120, 740);
        Render((FrameworkElement)changelog.Content, Path.Combine(output, "changelog-minimum.png"), 860, 540);
        changelog.Close();
        var dialogModel = new MessageDialogViewModel("Удаление компонента", "Удалить выбранный компонент?", true, "Удалить");
        var dialog = new MessageDialogView { DataContext = dialogModel };
        Render((FrameworkElement)dialog.Content, Path.Combine(output, "confirmation.png"), 520, 170);
        Check(Descendants<TextBlock>((DependencyObject)dialog.Content).Single(block => block.Text == dialogModel.Message)
                .Foreground == Application.Current.FindResource("Fg.Primary"),
            "The confirmation message must remain legible outside the shell");
        var dialogButtons = Descendants<Button>((DependencyObject)dialog.Content).ToArray();
        Check(dialogButtons.Single(button => Equals(button.Content, "Отмена")) is { IsDefault: true }, "Delete confirmation lost its safe default");
        Check(!dialogButtons.Single(button => Equals(button.Content, "Удалить")).IsDefault, "Delete became the default action");
        var modal = new KeepShell.ViewModels.ModalHostViewModel();
        var confirmation = modal.ShowAsync(dialogModel);
        dialogModel.TryAccept();
        Check(!AwaitResult(confirmation), "Enter accepted a destructive confirmation");
    }
}
