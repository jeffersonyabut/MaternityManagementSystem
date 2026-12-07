using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MaternityManagementSystem.Behaviors;

/// <summary>
/// Opens a closed ComboBox when its field is clicked, while leaving the
/// template's dropdown toggle responsible for arrow clicks.
/// </summary>
public static class ComboBoxClickBehavior
{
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
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp),
                handledEventsToo: true);
        }
        else
        {
            comboBox.RemoveHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnPreviewMouseLeftButtonUp));
        }
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ComboBox comboBox ||
            !comboBox.IsEnabled ||
            comboBox.IsDropDownOpen)
        {
            return;
        }

        var dropDownToggle = comboBox.Template.FindName("DropDownToggle", comboBox) as ToggleButton;
        if (dropDownToggle is null || !IsWithin(e.OriginalSource as DependencyObject, dropDownToggle))
        {
            comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true);
        }
    }

    private static bool IsWithin(DependencyObject? source, DependencyObject target)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, target))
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
