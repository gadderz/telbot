using Telbot.Telegram;

namespace Telbot.Windows;

internal static class LoginDialog
{
    public static string Prompt(Control dispatcher, IWin32Window? owner, LoginPrompt request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return dispatcher.Invoke(() => ShowPrompt(dispatcher, owner, request, cancellationToken));
    }

    private static string ShowPrompt(Control dispatcher, IWin32Window? owner, LoginPrompt request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var dialog = new Form
        {
            Text = request.Title, ClientSize = new Size(428, 170), BackColor = Color.White,
            StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, TopMost = owner is null,
        };

        var formLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18) };
        formLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var message = Theme.CreateLabel(request.Instructions);
        message.Dock = DockStyle.Fill;
        var input = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = request.MaskInput, AccessibleName = request.Instructions };
        var cancelButton = Theme.CreateButton("Cancel");
        cancelButton.DialogResult = DialogResult.Cancel;
        var confirmButton = Theme.CreateButton(request.ConfirmButtonText, primary: true);
        confirmButton.DialogResult = DialogResult.OK;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([confirmButton, cancelButton]);
        formLayout.Controls.Add(message, 0, 0);
        formLayout.Controls.Add(input, 0, 1);
        formLayout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(formLayout);
        dialog.AcceptButton = confirmButton;
        dialog.CancelButton = cancelButton;
        dialog.ActiveControl = input;

        using var cancellationRegistration = cancellationToken.Register(() => dispatcher.BeginInvoke(() =>
        {
            if (!dialog.IsDisposed) dialog.DialogResult = DialogResult.Cancel;
        }));
        if (dialog.ShowDialog(owner) != DialogResult.OK) throw new OperationCanceledException();
        return input.Text;
    }
}
