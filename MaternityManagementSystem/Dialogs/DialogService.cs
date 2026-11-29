
using System.Windows;

namespace MaternityManagementSystem.Dialogs;

public class DialogService
{
    public bool ShowConfirmation(
        string title,
        string message,
        string confirmText = "Confirm",
        string cancelText = "Cancel")
    {
        CustomDialog dialog = CreateDialog(
            DialogType.Confirmation,
            title,
            message,
            confirmText,
            cancelText,
            showCancel: true);

        return dialog.ShowDialog() == true;
    }

    public string? ShowInput(
        string title,
        string message,
        string inputPlaceholder = "",
        string initialInput = "",
        string confirmText = "Submit",
        string cancelText = "Cancel")
    {
        CustomDialog dialog = CreateDialog(
            DialogType.Input,
            title,
            message,
            confirmText,
            cancelText,
            showCancel: true,
            showInput: true,
            inputPlaceholder: inputPlaceholder,
            initialInput: initialInput);

        return dialog.ShowDialog() == true
            ? dialog.InputValue
            : null;
    }

    public void ShowSuccess(string title, string message)
    {
        ShowMessage(DialogType.Success, title, message);
    }

    public void ShowError(string title, string message)
    {
        ShowMessage(DialogType.Error, title, message);
    }

    public void ShowWarning(string title, string message)
    {
        ShowMessage(DialogType.Warning, title, message);
    }

    public void ShowInformation(string title, string message)
    {
        ShowMessage(DialogType.Information, title, message);
    }

    private void ShowMessage(
        DialogType type,
        string title,
        string message)
    {
        CustomDialog dialog = CreateDialog(
            type,
            title,
            message,
            confirmText: "OK",
            showCancel: false);

        dialog.ShowDialog();
    }

    private CustomDialog CreateDialog(
        DialogType type,
        string title,
        string message,
        string confirmText,
        string cancelText = "Cancel",
        bool showCancel = true,
        bool showInput = false,
        string inputPlaceholder = "",
        string initialInput = "")
    {
        CustomDialog dialog = new();

        Window? owner = Application.Current?.MainWindow;

        if (owner != null && owner != dialog)
        {
            dialog.Owner = owner;
        }

        dialog.Configure(
            title,
            message,
            confirmText,
            cancelText,
            showCancel,
            showInput,
            inputPlaceholder,
            initialInput);

        ApplyAppearance(dialog, type);

        return dialog;
    }

    private static void ApplyAppearance(
        CustomDialog dialog,
        DialogType type)
    {
        string icon;
        string accentResourceKey;

        switch (type)
        {
            case DialogType.Confirmation:
                icon = "?";
                accentResourceKey = "StatusConfirmedAccent";
                break;

            case DialogType.Input:
                icon = "✎";
                accentResourceKey = "StatusConfirmedAccent";
                break;

            case DialogType.Success:
                icon = "✓";
                accentResourceKey = "StatusSuccessAccent";
                break;

            case DialogType.Error:
                icon = "×";
                accentResourceKey = "StatusErrorAccent";
                break;

            case DialogType.Warning:
                icon = "!";
                accentResourceKey = "StatusWarningAccent";
                break;

            default:
                icon = "i";
                accentResourceKey = "StatusConfirmedAccent";
                break;
        }

        dialog.SetSemanticAppearance(icon, accentResourceKey, destructive: type == DialogType.Error);
    }
}
