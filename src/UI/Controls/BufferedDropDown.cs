using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Stash
{
    // A popup whose whole content is composed off-screen and shown in one frame.
    // Without this, each row of a menu paints separately and the menu visibly builds up.
    // Every dropdown, menu and list in the app is one of these, and all have rounded corners.
    internal sealed class BufferedDropDown : ToolStripDropDown
    {
        private const int WsExComposited = 0x02000000;
        private const int DwmWindowCornerPreference = 33;
        private const int DwmBorderColor = 34;
        private const int DwmCornerRound = 2;
        private const int FallbackRadius = 8;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);

        // Windows 11 rounds and antialiases the corners itself; older versions get a clipped region.
        // Environment.OSVersion reports Windows 8 to apps without an OS manifest, so read the build number.
        private static readonly bool SystemRoundsCorners = GetWindowsBuild() >= 22000;
        private bool systemRounded;

        private BufferedDropDown(Control content, bool shadow)
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Margin = Padding.Empty;
            Padding = Padding.Empty;
            AutoSize = false;
            Size = content.Size;
            BackColor = Theme.BgSurface;
            // The classic shadow is square and would show behind rounded corners.
            DropShadowEnabled = shadow && !SystemRoundsCorners;
            Items.Add(new ToolStripControlHost(content)
            {
                Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = content.Size
            });
        }

        internal static BufferedDropDown Create(Control content, bool shadow)
        {
            return new BufferedDropDown(content, shadow);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= WsExComposited;
                return parameters;
            }
        }

        private static int GetWindowsBuild()
        {
            try
            {
                object build = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", null);
                int number;
                return build != null && int.TryParse(build.ToString(), out number) ? number : 0;
            }
            catch (System.Security.SecurityException) { return 0; }
            catch (System.IO.IOException) { return 0; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SystemRoundsCorners)
            {
                int corner = DwmCornerRound;
                systemRounded = DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref corner, sizeof(int)) == 0;
                if (systemRounded)
                {
                    // Match the border the content panels draw (COLORREF is 0x00BBGGRR).
                    int border = Theme.BorderHover.R | Theme.BorderHover.G << 8 | Theme.BorderHover.B << 16;
                    DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, sizeof(int));
                }
            }
            ApplyFallbackCorners();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ApplyFallbackCorners();
        }

        private void ApplyFallbackCorners()
        {
            if (systemRounded || !IsHandleCreated || Width <= 0 || Height <= 0) return;
            int diameter = Dpi.Px(FallbackRadius) * 2;
            // The window owns the region after SetWindowRgn succeeds.
            SetWindowRgn(Handle, CreateRoundRectRgn(0, 0, Width + 1, Height + 1, diameter, diameter), true);
        }

        // Resizes the popup and its hosted content together (for content that grows while open).
        internal void FitContent(Size size)
        {
            Items[0].Size = size;
            Size = size;
        }
    }
}
