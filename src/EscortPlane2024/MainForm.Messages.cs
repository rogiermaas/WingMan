namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private readonly Dictionary<string, string> lastNotices = [];
    private readonly ListBox messageHistory = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
    private readonly List<Button> messageButtons = [];
    private Form? messageWindow;
    private int unreadMessages;

    private Button MessagesButton()
    {
        var button = Button("Messages");
        button.AutoSize = false; button.Size = new(115, 28);
        messageButtons.Add(button);
        StyleButton(button);
        button.Click += (_, _) =>
        {
            if (messageWindow == null)
            {
                messageWindow = new Form { Text = "WingMan messages", ClientSize = new(655, 265), MinimumSize = new(440, 180),
                    ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent };
                messageWindow.Controls.Add(messageHistory);
                messageWindow.FormClosing += (_, e) =>
                {
                    if (e.CloseReason != CloseReason.UserClosing) return;
                    e.Cancel = true;
                    messageWindow.Hide();
                };
            }
            if (!messageWindow.Visible) messageWindow.Show(this);
            messageWindow.Activate();
            unreadMessages = 0;
            foreach (var control in messageButtons) control.Text = "Messages";
        };
        return button;
    }

    private void Notice(string category, string? message)
    {
        var text = message?.Trim() ?? "";
        if (lastNotices.GetValueOrDefault(category) == text) return;
        lastNotices[category] = text;
        if (text.Length == 0) return;
        var wasAtEnd = messageHistory.Items.Count == 0
            || messageHistory.TopIndex + messageHistory.ClientSize.Height / messageHistory.ItemHeight >= messageHistory.Items.Count - 1;
        if (messageHistory.Items.Count >= 150) messageHistory.Items.RemoveAt(0);
        messageHistory.Items.Add($"{DateTime.Now:HH:mm:ss}   {category}   {text.Replace('\n', ' ')}");
        if (wasAtEnd) messageHistory.TopIndex = messageHistory.Items.Count - 1;
        if (messageWindow?.Visible == true) return;
        unreadMessages = Math.Min(99, unreadMessages + 1);
        foreach (var button in messageButtons) button.Text = $"Messages ({unreadMessages})";
    }
}
