using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MaternityManagementSystem.Behaviors;

/// <summary>
/// Opens a DatePicker calendar from its input field. The template button keeps
/// its native toggle, and popup calendar interactions remain independent.
/// </summary>
public static class DatePickerClickBehavior
{
    private static readonly DependencyProperty InputFieldProperty =
        DependencyProperty.RegisterAttached(
            "InputField",
            typeof(DatePickerTextBox),
            typeof(DatePickerClickBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty SuppressNextFieldMouseUpProperty =
        DependencyProperty.RegisterAttached(
            "SuppressNextFieldMouseUp",
            typeof(bool),
            typeof(DatePickerClickBehavior),
            new PropertyMetadata(false));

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
        if (dependencyObject is not DatePicker datePicker || Equals(e.OldValue, e.NewValue))
        {
            return;
        }

        if (e.NewValue is true)
        {
            datePicker.Loaded += DatePicker_Loaded;
            datePicker.Unloaded += DatePicker_Unloaded;
            datePicker.SelectedDateChanged += OnSelectedDateChanged;

            if (datePicker.IsLoaded)
            {
                AttachInputFieldHandlers(datePicker);
            }
        }
        else
        {
            datePicker.Loaded -= DatePicker_Loaded;
            datePicker.Unloaded -= DatePicker_Unloaded;
            datePicker.SelectedDateChanged -= OnSelectedDateChanged;
            DetachInputFieldHandlers(datePicker);
        }
    }

    private static void DatePicker_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is DatePicker datePicker && GetOpenCalendarOnFieldClick(datePicker))
        {
            AttachInputFieldHandlers(datePicker);
        }
    }

    private static void DatePicker_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is DatePicker datePicker)
        {
            DetachInputFieldHandlers(datePicker);
            datePicker.ClearValue(SuppressNextFieldMouseUpProperty);
        }
    }

    private static void AttachInputFieldHandlers(DatePicker datePicker)
    {
        datePicker.ApplyTemplate();
        DatePickerTextBox? inputField =
            datePicker.Template.FindName("PART_TextBox", datePicker) as DatePickerTextBox;
        var previousInputField = datePicker.GetValue(InputFieldProperty) as DatePickerTextBox;

        if (ReferenceEquals(inputField, previousInputField))
        {
            return;
        }

        DetachInputFieldHandlers(datePicker);
        if (inputField is null)
        {
            return;
        }

        datePicker.SetValue(InputFieldProperty, inputField);
        inputField.AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnInputFieldPreviewMouseLeftButtonDown),
            handledEventsToo: true);
        inputField.AddHandler(
            UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnInputFieldPreviewMouseLeftButtonUp),
            handledEventsToo: true);
    }

    private static void DetachInputFieldHandlers(DatePicker datePicker)
    {
        if (datePicker.GetValue(InputFieldProperty) is DatePickerTextBox inputField)
        {
            inputField.RemoveHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnInputFieldPreviewMouseLeftButtonDown));
            inputField.RemoveHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnInputFieldPreviewMouseLeftButtonUp));
            datePicker.ClearValue(InputFieldProperty);
        }
    }

    private static void OnInputFieldPreviewMouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (sender is not DatePickerTextBox { TemplatedParent: DatePicker datePicker })
        {
            return;
        }

        // Clear stale suppression if a previous press lost its release outside
        // the field. The current press can then set a fresh one if it closes.
        datePicker.ClearValue(SuppressNextFieldMouseUpProperty);

        if (datePicker.IsEnabled && datePicker.IsDropDownOpen)
        {
            // The click is also outside the StaysOpen=false popup. Close on
            // press and suppress the corresponding release from reopening it.
            datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, false);
            datePicker.SetValue(SuppressNextFieldMouseUpProperty, true);
        }
    }

    private static void OnInputFieldPreviewMouseLeftButtonUp(
        object sender,
        MouseButtonEventArgs e)
    {
        if (sender is not DatePickerTextBox { TemplatedParent: DatePicker datePicker })
        {
            return;
        }

        if ((bool)datePicker.GetValue(SuppressNextFieldMouseUpProperty))
        {
            datePicker.ClearValue(SuppressNextFieldMouseUpProperty);
            return;
        }

        if (datePicker.IsEnabled && !datePicker.IsDropDownOpen)
        {
            // Open after release so the popup does not see the opening press as
            // an outside click. The icon button continues to toggle natively.
            datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, true);
        }
    }

    private static void OnSelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is DatePicker datePicker && datePicker.IsDropDownOpen)
        {
            datePicker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, false);
        }
    }
}
