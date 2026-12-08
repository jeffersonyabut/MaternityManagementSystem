using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Runtime.CompilerServices;

namespace MaternityManagementSystem.Behaviors;

/// <summary>
/// Opens a DatePicker calendar when the user clicks anywhere on the control while
/// leaving the click unhandled so the DatePickerTextBox retains its normal text behavior.
/// </summary>
public static class DatePickerClickBehavior
{
    private sealed class ClickState
    {
        public bool WasCalendarOpen { get; set; }
    }

    private static readonly ConditionalWeakTable<DatePicker, ClickState> ClickStates = new();

    public static readonly DependencyProperty OpenCalendarOnFieldClickProperty =
        DependencyProperty.RegisterAttached(
            "OpenCalendarOnFieldClick",
            typeof(bool),
            typeof(DatePickerClickBehavior),
            new PropertyMetadata(false, OnOpenCalendarOnFieldClickChanged));

    public static bool GetOpenCalendarOnFieldClick(DependencyObject element) =>
        (bool)element.GetValue(OpenCalendarOnFieldClickProperty);

    public static void SetOpenCalendarOnFieldClick(DependencyObject element, bool value) =>
        element.SetValue(OpenCalendarOnFieldClickProperty, value);

    private static void OnOpenCalendarOnFieldClickChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not DatePicker datePicker)
        {
            return;
        }

        if (e.NewValue is true)
        {
            datePicker.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonDown),
                handledEventsToo: true);
            datePicker.AddHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp),
                handledEventsToo: true);
        }
        else
        {
            datePicker.RemoveHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonDown));
            datePicker.RemoveHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp));
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is DatePicker datePicker)
        {
            ClickStates.GetValue(datePicker, static _ => new ClickState()).WasCalendarOpen = datePicker.IsDropDownOpen;
        }
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DatePicker datePicker || !datePicker.IsEnabled)
        {
            return;
        }

        var wasCalendarOpen = ClickStates.TryGetValue(datePicker, out var state) && state.WasCalendarOpen;
        datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, !wasCalendarOpen);
    }
}
