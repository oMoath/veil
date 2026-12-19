using System.Windows.Forms;

namespace Veil.UI;

internal static class Dialogs
{
    public static void Info(string message) =>
        MessageBox.Show(message, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Error(string message) =>
        MessageBox.Show(message, AppInfo.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);

    public static bool Confirm(string message) =>
        MessageBox.Show(message, AppInfo.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
}
