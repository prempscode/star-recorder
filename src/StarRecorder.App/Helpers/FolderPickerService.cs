using System;
using System.Windows.Forms;

namespace StarRecorder.App.Helpers;

public static class FolderPickerService
{
    public static string? PickFolder(string initialFolder, string title)
    {
        using FolderBrowserDialog dialog = new()
        {
            Description = title,
            ShowNewFolderButton = true
        };

        if (!string.IsNullOrWhiteSpace(initialFolder))
        {
            dialog.SelectedPath = initialFolder;
        }

        DialogResult result = dialog.ShowDialog();

        return result == DialogResult.OK
            ? dialog.SelectedPath
            : null;
    }
}
