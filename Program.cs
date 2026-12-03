using NaturalLifeWallpaper;

ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

namespace NaturalLifeWallpaper
{
    public class MainForm : Form
    {
        private readonly TextBox _url = new()
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "URL do vídeo ou stream"
        };
        private readonly CheckBox _stabilize = new()
        {
            Text = "Estabilizar imagem (experimental; pode elevar o uso da CPU)",
            AutoSize = true
        };
        private readonly Button _apply = new() { Text = "Aplicar wallpaper", AutoSize = true };
        private readonly Button _stop = new() { Text = "Parar wallpaper", AutoSize = true, Enabled = false };
        private WallpaperForm? _wallpaper;

        public MainForm()
        {
            Text = "Natural Life Wallpaper";
            Width = 560;
            Height = 150;
            MinimumSize = new Size(420, 150);
            StartPosition = FormStartPosition.CenterScreen;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 2,
                RowCount = 3
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var label = new Label
            {
                Text = "Cole a URL de um vídeo ou stream:",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(3, 3, 3, 8)
            };
            layout.Controls.Add(label, 0, 0);
            layout.SetColumnSpan(label, 2);
            layout.Controls.Add(_url, 0, 1);
            layout.Controls.Add(_apply, 1, 1);
            layout.Controls.Add(_stabilize, 0, 2);
            layout.Controls.Add(_stop, 1, 2);
            Controls.Add(layout);

            _apply.Click += (_, _) => ApplyWallpaper();
            _url.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    ApplyWallpaper();
                    e.SuppressKeyPress = true;
                }
            };
            _stop.Click += (_, _) => StopWallpaper();
        }

        private void ApplyWallpaper()
        {
            string url = _url.Text.Trim();
            if (url.Length == 0)
            {
                MessageBox.Show(this, "Informe a URL do vídeo ou stream.", "URL necessária",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                _url.Focus();
                return;
            }

            try
            {
                if (_wallpaper is not null)
                {
                    _wallpaper.Play(url, _stabilize.Checked);
                    return;
                }

                var wallpaper = new WallpaperForm();
                wallpaper.Show();
                try
                {
                    wallpaper.Start(url, _stabilize.Checked);
                    _wallpaper = wallpaper;
                    _stop.Enabled = true;
                }
                catch
                {
                    wallpaper.Close();
                    throw;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Não foi possível iniciar o wallpaper",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void StopWallpaper()
        {
            _wallpaper?.Close();
            _wallpaper = null;
            _stop.Enabled = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopWallpaper();
            base.OnFormClosing(e);
        }
    }
}
