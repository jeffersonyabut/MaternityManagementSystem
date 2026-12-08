using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Runtime.CompilerServices;

namespace MaternityManagementSystem.Behaviors;

/// <summary>
/// Opens a closed ComboBox when its field is clicked, while leaving the
/// template's dropdown toggle responsible for arrow clicks.
/// </summary>
public static class ComboBoxClickBehavior
{
    private sealed class ClickState
    {
        public bool WasDropDownOpen { get; set; }
    }

    private static readonly ConditionalWeakTable<ComboBox, ClickState> ClickStates = new();

    public static readonly DependencyProperty OpenDropDownOnFieldClickProperty =
        DependencyProperty.RegisterAttached(
            "OpenDropDownOnFieldClick",
            typeof(bool),
            typeof(ComboBoxClickBehavior),
            new PropertyMetadata(false, OnOpenDropDownOnFieldClickChanged));

    public static bool GetOpenDropDownOnFieldClick(DependencyObject element) =>
        (bool)element.GetValue(OpenDropDownOnFieldClickProperty);

    public static void SetOpenDropDownOnFieldClick(DependencyObject element, bool value) =>
        element.SetValue(OpenDropDownOnFieldClickProperty, value);

    private static void OnOpenDropDownOnFieldClickChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not ComboBox comboBox)
        {
            return;
        }

        if (e.NewValue is true)
        {
            comboBox.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonDown),
                handledEventsToo: true);
            comboBox.AddHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp),
                handledEventsToo: true);
        }
        else
        {
            comboBox.RemoveHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonDown));
            comboBox.RemoveHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp));
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ComboBox comboBox)
        {
            ClickStates.GetValue(comboBox, static _ => new ClickState()).WasDropDownOpen = comboBox.IsDropDownOpen;
        }
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ComboBox comboBox || !comboBox.IsEnabled)
        {
            return;
        }

        var wasDropDownOpen = ClickStates.TryGetValue(comboBox, out var state) && state.WasDropDownOpen;
        comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, !wasDropDownOpen);
    }
}
