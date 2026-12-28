using System.Drawing;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        using var window = new Form
        {
            Text = "WingMan Demo",
            ClientSize = new Size(430, 225),
            StartPosition = FormStartPosition.CenterScreen,
            BackColor = Color.FromArgb(17, 26, 39),
            ForeColor = Color.White,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(20)
        };
        var heading = new Label
        {
            Text = "WingMan Demo",
            Font = new Font(window.Font.FontFamily, 18, FontStyle.Bold),
            AutoSize = true
        };
        var description = new Label
        {
            Text = "Simulated data only",
            ForeColor = Color.LightSkyBlue,
            AutoSize = true
        };
        var flight = new Label { Anchor = AnchorStyles.Left, AutoSize = true };
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        content.Controls.Add(heading, 0, 0);
        content.Controls.Add(description, 0, 1);
        content.Controls.Add(flight, 0, 2);
        window.Controls.Add(content);

        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        var frame = 0;
        void Render()
        {
            var seconds = frame * 0.5;
            var range = 4.0 + 1.5 * Math.Cos(seconds / 18);
            var headingDegrees = (270 + (int)(seconds * 2)) % 360;
            flight.Text = $"Lead: Demo 01\nRange: {range:0.00} NM\nHeading: {headingDegrees:000}°\nAltitude: 12,000 ft";
            frame = (frame + 1) % 5760;
        }

        timer.Tick += (_, _) => Render();
        Render();
        timer.Start();
        Application.Run(window);
    }
}
