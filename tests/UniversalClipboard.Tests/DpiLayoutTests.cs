using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Images;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests;

public sealed class DpiLayoutTests
{
    public static IEnumerable<object[]> LayoutCases()
    {
        foreach (var window in new[] { "Picker", "Redis", "Hotkey", "Images" })
        {
            foreach (var dpi in new[] { 96, 120, 144, 192 })
            {
                yield return [window, dpi, false];
                yield return [window, dpi, true];
            }
        }
    }

    [Theory]
    [MemberData(nameof(LayoutCases))]
    public void WindowsKeepControlsUsableAcrossDpiChanges(string window, int dpi, bool largerText)
    {
        RunSta(() =>
        {
            using var form = CreateForm(window);
            using var font = new Font(form.Font.FontFamily, form.Font.SizeInPoints * (largerText ? 1.3F : 1F));
            form.Font = font;
            _ = form.Handle;
            form.PerformAutoScale();
            typeof(DpiAwareForm).GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [EventArgs.Empty]);
            ChangeDpi(form, dpi);
            LayoutChildren(form);

            Assert.Equal(dpi, form.DeviceDpi);
            if (form is ClipboardHistoryPickerForm picker)
            {
                AssertPickerLayout(picker);
            }
            else
            {
                AssertSettingsLayout(form);
            }
        });
    }

    [Theory]
    [InlineData("Redis")]
    [InlineData("Hotkey")]
    [InlineData("Images")]
    public void SettingsKeepButtonsVisibleAndScrollOnSmallWorkAreas(string window)
    {
        RunSta(() =>
        {
            using var form = CreateForm(window);
            using var largerFont = new Font(form.Font.FontFamily, form.Font.SizeInPoints * 1.3F);
            form.Font = largerFont;
            _ = form.Handle;
            form.PerformAutoScale();
            var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            var viewport = Assert.IsType<Panel>(root.GetControlFromPosition(0, 0));
            var content = Assert.IsType<TableLayoutPanel>(Assert.Single(viewport.Controls.Cast<Control>()));
            var message = content.Controls.OfType<Label>().Last(label => content.GetColumnSpan(label) == 2);
            message.Text = string.Join(Environment.NewLine,
                Enumerable.Repeat("A longer settings message must remain readable without hiding the action buttons.", 6));
            var area = new Rectangle(-1000, 40, 480, 240);
            form.FitToWorkingArea(area);
            LayoutChildren(form);

            Assert.True(area.Contains(form.Bounds));
            AssertSettingsLayout(form);
            Assert.True(viewport.VerticalScroll.Visible, "Settings must scroll instead of clipping fields.");
        });
    }

    [Fact]
    public void PickerRestoresItsSizeAndDrawingMetricsAfterDpiRoundTrip()
    {
        RunSta(() =>
        {
            using var form = new ClipboardHistoryPickerForm();
            _ = form.Handle;
            form.PerformAutoScale();
            ChangeDpi(form, 96);
            var originalSize = form.ClientSize;
            var list = GetPickerList(form);
            var originalHeight = list.ItemHeight;
            var menuBounds = typeof(ClipboardHistoryPickerForm)
                .GetMethod("GetImageMenuBounds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var originalMenu = (Rectangle)menuBounds.Invoke(form, [new Rectangle(0, 0, list.Width, list.ItemHeight)])!;

            ChangeDpi(form, 192);
            Assert.True(list.ItemHeight >= originalHeight * 2 - 2, "Image rows did not scale with DPI.");
            var scaledMenu = (Rectangle)menuBounds.Invoke(form, [new Rectangle(0, 0, list.Width, list.ItemHeight)])!;
            Assert.True(scaledMenu.Width >= originalMenu.Width * 2 - 2, "Image menu hit targets did not scale.");
            ChangeDpi(form, 120);
            ChangeDpi(form, 96);
            LayoutChildren(form);

            Assert.Equal(originalSize, form.ClientSize);
            Assert.InRange(list.ItemHeight, originalHeight - 1, originalHeight + 1);
            AssertPickerLayout(form);
        });
    }

    private static void AssertPickerLayout(ClipboardHistoryPickerForm form)
    {
        var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
        var header = Assert.IsType<TableLayoutPanel>(root.GetControlFromPosition(0, 0));
        var toolbar = Assert.IsType<TableLayoutPanel>(header.GetControlFromPosition(0, 2));
        var search = Assert.IsType<Panel>(toolbar.GetControlFromPosition(0, 0));
        var filters = Assert.IsType<FlowLayoutPanel>(toolbar.GetControlFromPosition(1, 0));
        var footer = Assert.IsType<Label>(root.GetControlFromPosition(0, 3));
        Assert.True(search.Right <= filters.Left, "Search overlaps the filter buttons.");
        Assert.True(search.Width >= form.LogicalToDeviceUnits(100), "Search became too narrow.");
        var input = Assert.IsType<TextBox>(Assert.Single(search.Controls.Cast<Control>()));
        Assert.True(input.PreferredHeight <= search.ClientSize.Height - search.Padding.Vertical,
            "Search text is clipped vertically.");
        Assert.True(footer.Height >= footer.GetPreferredSize(new Size(footer.Width, 0)).Height,
            "Footer text cannot wrap.");
        Assert.True(root.ClientRectangle.Contains(footer.Bounds), "Footer is clipped.");
        Assert.All(filters.Controls.Cast<Button>(), button =>
            Assert.True(filters.ClientRectangle.Contains(button.Bounds), $"{button.Text} is clipped."));
        Assert.True(GetPickerList(form).ClientSize.Height >= GetPickerList(form).ItemHeight,
            "The picker must show at least one full history row on a constrained display.");
    }

    private static void AssertSettingsLayout(Form form)
    {
        var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
        var viewport = Assert.IsType<Panel>(root.GetControlFromPosition(0, 0));
        var buttons = Assert.IsType<FlowLayoutPanel>(root.GetControlFromPosition(0, 1));
        Assert.True(root.ClientRectangle.Contains(buttons.Bounds), "Settings buttons are off screen.");
        Assert.True(viewport.Bottom <= buttons.Top, "Content overlaps the settings buttons.");
        Assert.All(buttons.Controls.Cast<Button>(), button =>
            Assert.True(buttons.ClientRectangle.Contains(button.Bounds), $"{button.Text} is clipped."));
        var content = Assert.IsType<TableLayoutPanel>(Assert.Single(viewport.Controls.Cast<Control>()));
        foreach (var control in content.Controls.Cast<Control>())
        {
            Assert.True(content.ClientRectangle.Contains(control.Bounds), $"{control.Text} is clipped.");
            if (control is Label label)
            {
                var required = label.GetPreferredSize(new Size(label.Width, 0));
                Assert.True(label.Height >= required.Height,
                    $"{label.Text} has size {label.Size}, but needs {required} at {form.DeviceDpi} DPI.");
            }
        }
    }

    private static ListBox GetPickerList(Form form)
    {
        var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
        return Assert.IsType<ListBox>(root.GetControlFromPosition(0, 1));
    }

    private static DpiAwareForm CreateForm(string window)
    {
        var directory = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        var configStore = new JsonAppConfigStore(Path.Combine(directory, "config.json"));
        var secretStore = new UnusedSecretStore();
        return window switch
        {
            "Picker" => new ClipboardHistoryPickerForm(),
            "Redis" => new RedisConfigurationDialog(new RedisConfigurationPresenter(configStore, secretStore)),
            "Hotkey" => new HotkeyConfigurationDialog(configStore),
            "Images" => new ImageSyncConfigurationDialog(
                new ImageSyncSettingsStore(Path.Combine(directory, "images.json")), secretStore),
            _ => throw new ArgumentOutOfRangeException(nameof(window))
        };
    }

    private static void LayoutChildren(Control control)
    {
        control.PerformLayout();
        foreach (Control child in control.Controls)
        {
            LayoutChildren(child);
        }
    }

    private static void ChangeDpi(Form form, int dpi)
    {
        // Exercise WinForms' DPI message path without changing any monitor settings.
        var bounds = form.Bounds;
        var rectangle = new NativeRectangle
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Right = bounds.Left + (int)Math.Round(bounds.Width * (double)dpi / form.DeviceDpi),
            Bottom = bounds.Top + (int)Math.Round(bounds.Height * (double)dpi / form.DeviceDpi)
        };
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<NativeRectangle>());
        try
        {
            Marshal.StructureToPtr(rectangle, memory, false);
            _ = SendMessage(form.Handle, 0x02E0, (nint)((dpi << 16) | dpi), memory);
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private sealed class UnusedSecretStore : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();
    }

    internal static class DpiTestEnvironment
    {
        [ModuleInitializer]
        internal static void Initialize()
            => Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
    }
}
