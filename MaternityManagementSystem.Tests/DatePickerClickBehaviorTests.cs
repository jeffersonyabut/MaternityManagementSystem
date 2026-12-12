using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MaternityManagementSystem.Behaviors;

namespace MaternityManagementSystem.Tests;

public sealed class DatePickerClickBehaviorTests
{
    [Fact]
    public void ToggleButtonClick_OpensThenClosesCalendar()
    {
        RunWithDatePicker(datePicker =>
        {
            var button = Assert.IsType<Button>(datePicker.Template.FindName("PART_Button", datePicker));

            RaisePreviewMouseUp(button);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Assert.True(datePicker.IsDropDownOpen);

            RaisePreviewMouseUp(button);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Assert.False(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void InputFieldClick_OpensClosedCalendar()
    {
        RunWithDatePicker(datePicker =>
        {
            var inputField = GetInputField(datePicker);
            RaiseInputFieldClick(inputField);
            Assert.True(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void InputFieldClick_ClosesOpenCalendar()
    {
        RunWithOpenCalendar((datePicker, _, _) =>
        {
            RaiseInputFieldClick(GetInputField(datePicker));
            Assert.False(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void InputFieldClosingPress_DoesNotReopenOnMouseUp()
    {
        RunWithOpenCalendar((datePicker, _, _) =>
        {
            var inputField = GetInputField(datePicker);

            RaisePreviewMouseDown(inputField);
            Assert.False(datePicker.IsDropDownOpen);

            RaisePreviewMouseUp(inputField);
            Assert.False(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void InputFieldRemainsUsableIfPriorPressLosesMouseUp()
    {
        RunWithOpenCalendar((datePicker, _, _) =>
        {
            var inputField = GetInputField(datePicker);
            RaisePreviewMouseDown(inputField);
            Assert.False(datePicker.IsDropDownOpen);

            // Simulate a release routed outside the DatePicker, then click the
            // field again. A stale suppression flag must not swallow this open.
            RaiseInputFieldClick(inputField);
            Assert.True(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void MonthAndYearNavigationClicks_KeepCalendarOpen()
    {
        RunWithOpenCalendar((datePicker, calendar, _) =>
        {
            calendar.ApplyTemplate();
            var calendarItem = Assert.IsType<CalendarItem>(
                calendar.Template.FindName("PART_CalendarItem", calendar));
            calendarItem.ApplyTemplate();
            var nextButton = Assert.IsAssignableFrom<ButtonBase>(
                calendarItem.Template.FindName("PART_NextButton", calendarItem));

            DateTime monthBeforeNavigation = calendar.DisplayDate;
            RaiseButtonClick(nextButton);
            Assert.NotEqual(monthBeforeNavigation, calendar.DisplayDate);
            Assert.True(datePicker.IsDropDownOpen);

            calendar.DisplayMode = CalendarMode.Year;
            DateTime yearBeforeNavigation = calendar.DisplayDate;
            RaiseButtonClick(nextButton);
            Assert.NotEqual(yearBeforeNavigation, calendar.DisplayDate);
            Assert.True(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void SelectingDate_ClosesCalendarNormally()
    {
        RunWithOpenCalendar((datePicker, calendar, _) =>
        {
            calendar.SelectedDate = new DateTime(2026, 12, 15);

            Assert.Equal(calendar.SelectedDate, datePicker.SelectedDate);
            Assert.False(datePicker.IsDropDownOpen);
        });
    }

    [Fact]
    public void Popup_RemainsConfiguredForOutsideClickDismissal()
    {
        RunWithOpenCalendar((datePicker, _, popup) =>
        {
            Assert.False(popup.StaysOpen);

            popup.IsOpen = false;

            Assert.False(datePicker.IsDropDownOpen);
        });
    }

    private static void RunWithOpenCalendar(Action<DatePicker, Calendar, Popup> action) =>
        RunWithDatePicker(datePicker =>
        {
            datePicker.IsDropDownOpen = true;
            var popup = Assert.IsType<Popup>(datePicker.Template.FindName("PART_Popup", datePicker));
            var calendar = Assert.IsType<Calendar>(popup.Child);
            action(datePicker, calendar, popup);
        });

    private static void RunWithDatePicker(Action<DatePicker> action)
    {
        WpfTestHost.Run(() =>
        {
            var datePicker = new DatePicker();
            DatePickerClickBehavior.SetOpenCalendarOnFieldClick(datePicker, true);
            var window = new Window { Width = 320, Height = 180, Content = datePicker };
            window.Show();
            try
            {
                window.UpdateLayout();
                datePicker.ApplyTemplate();
                action(datePicker);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void RaisePreviewMouseUp(UIElement element) =>
        element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent
        });

    private static void RaisePreviewMouseDown(UIElement element) =>
        element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });

    private static void RaiseInputFieldClick(UIElement inputField)
    {
        RaisePreviewMouseDown(inputField);
        RaisePreviewMouseUp(inputField);
    }

    private static DatePickerTextBox GetInputField(DatePicker datePicker) =>
        Assert.IsType<DatePickerTextBox>(
            datePicker.Template.FindName("PART_TextBox", datePicker));

    private static void RaiseButtonClick(ButtonBase button) =>
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
}
