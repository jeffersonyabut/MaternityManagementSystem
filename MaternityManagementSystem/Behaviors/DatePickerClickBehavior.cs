using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MaternityManagementSystem.Behaviors;

/// <summary>
/// Opens a DatePicker calendar when the user clicks its text field while leaving
/// the click unhandled so the DatePickerTextBox retains its normal text behavior.
/// </summary>
public static class DatePickerClickBehavior
{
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
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp),
                handledEventsToo: true);
        }
        else
        {
            datePicker.RemoveHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp));
        }
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DatePicker datePicker || !datePicker.IsEnabled)
        {
            return;
        }

        var textBox = datePicker.Template.FindName("PART_TextBox", datePicker) as DatePickerTextBox;
        if (textBox is not null && IsWithinTextBox(e.OriginalSource as DependencyObject, textBox))
        {
            datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, true);
        }
    }

    private static bool IsWithinTextBox(DependencyObject? source, DatePickerTextBox textBox)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, textBox))
            {
                return true;
            }

            source = source is Visual or Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }
}
