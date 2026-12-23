using System.Drawing;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Images;
using UniversalClipboard.Pasting;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests;

public sealed class ClipboardHistoryPickerFormTests
{
    [Theory]
    [InlineData(10F, true, 1F)]
    [InlineData(10F, false, 1F)]
    [InlineData(13F, true, 1F)]
    [InlineData(13F, false, 1F)]
    [InlineData(10F, true, 1.25F)]
    [InlineData(10F, false, 1.5F)]
    [InlineData(10F, true, 2F)]
    public void HeaderFiltersAndFooterFitWithoutClipping(float fontSize, bool light, float scale)
    {
        RunSta(() =>
        {
            var theme = PickerTheme.Create(light, false);
            using var form = new ClipboardHistoryPickerForm(theme: theme);
            using var font = new Font("Segoe UI", fontSize);
            form.Font = font;
            _ = form.Handle;
            form.PerformAutoScale();
            typeof(DpiAwareForm).GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, [EventArgs.Empty]);
            Assert.Equal(form.LogicalToDeviceUnits(new Size(590, 550)), form.ClientSize);
            form.Scale(new SizeF(scale, scale));
            form.PerformLayout();
            var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            root.PerformLayout();
            var header = Assert.IsType<TableLayoutPanel>(root.GetControlFromPosition(0, 0));
            header.PerformLayout();
            var toolbar = Assert.IsType<TableLayoutPanel>(header.GetControlFromPosition(0, 2));
            toolbar.PerformLayout();
            var filters = Assert.IsType<FlowLayoutPanel>(toolbar.GetControlFromPosition(1, 0));
            filters.PerformLayout();
            var search = Assert.IsType<Panel>(toolbar.GetControlFromPosition(0, 0));
            var footer = Assert.IsType<Label>(root.GetControlFromPosition(0, 3));
            var items = Assert.IsType<ListBox>(root.GetControlFromPosition(0, 1));

            Assert.Equal(1d, form.Opacity);
            Assert.Equal(theme.WindowBackground, form.BackColor);
            Assert.True(search.Right <= filters.Left, "Search and filters overlap.");
            Assert.True(search.Width >= 100, "Search box is too narrow.");
            Assert.All(filters.Controls.Cast<Button>(), button =>
                Assert.True(button.Bottom <= filters.ClientSize.Height, $"{button.Text} is clipped."));
            Assert.True(items.ClientSize.Height >= 4 * items.ItemHeight, "Fewer than four rows fit.");
            Assert.True(footer.Bottom <= root.ClientSize.Height, "Footer is clipped.");
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThemeTextHasReadableContrast(bool light)
    {
        var theme = PickerTheme.Create(light, false);
        Assert.True(Contrast(theme.PrimaryText, theme.WindowBackground) >= 4.5);
        Assert.True(Contrast(theme.SecondaryText, theme.WindowBackground) >= 4.5);
        Assert.True(Contrast(theme.AccentText, theme.PanelBackground) >= 4.5);
        Assert.True(Contrast(theme.SelectedText, theme.CardSelectedBackground) >= 4.5);
        Assert.True(Contrast(theme.SelectedSecondaryText, theme.CardSelectedBackground) >= 4.5);
    }

    [Fact]
    public void HighContrastThemeUsesSystemColors()
    {
        var theme = PickerTheme.Create(true, true);
        Assert.Equal(SystemColors.Window, theme.WindowBackground);
        Assert.Equal(SystemColors.Highlight, theme.CardSelectedBackground);
        Assert.Equal(SystemColors.HighlightText, theme.SelectedText);
    }

    [Fact]
    public void ImagesFilterExplainsWhenImageSyncIsNotConfigured()
    {
        RunSta(() =>
        {
            var secretStore = new UnusedSecretStore();
            var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
            var imageService = new ImageClipService(
                new ImageSyncSettingsStore(Path.Combine(root, "image-sync.json")),
                secretStore,
                new JsonAppConfigStore(Path.Combine(root, "config.json")),
                new RedisConnectionOptionsFactory(secretStore));
            using var form = new ClipboardHistoryPickerForm(imageService);
            var loadState = typeof(ClipboardHistoryPickerForm)
                .GetMethod("LoadImageSyncStateAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            ((Task)loadState.Invoke(form, null)!).GetAwaiter().GetResult();
            form.ShowResult(ClipboardHistoryReadResult.Found(
                [new ClipboardHistoryItem("example", 7, DateTimeOffset.UtcNow)], "example"));
            var rootPanel = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            var header = Assert.IsType<TableLayoutPanel>(rootPanel.GetControlFromPosition(0, 0));
            var toolbar = Assert.IsType<TableLayoutPanel>(header.GetControlFromPosition(0, 2));
            var filters = Assert.IsType<FlowLayoutPanel>(toolbar.GetControlFromPosition(1, 0));
            var images = Assert.Single(filters.Controls.Cast<Button>(), button => button.Text == "Images");
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(images, [EventArgs.Empty]);
            var status = Assert.IsType<Label>(header.GetControlFromPosition(0, 1));

            Assert.Contains("Image sync is off", status.Text);
            Assert.Equal("Selected filter", images.AccessibleDescription);
        });
    }

    [Fact]
    public void KeyboardCanSelectAndPasteImage()
    {
        RunSta(() =>
        {
            using var form = new ClipboardHistoryPickerForm();
            var image = ClipboardHistoryItem.FromImage(new ImageClip
            {
                Id = Guid.NewGuid().ToString("N"),
                FileName = "example.png",
                ContentType = "image/png",
                CreatedUtc = DateTimeOffset.UtcNow,
                IsFile = true
            });
            form.ShowResult(ClipboardHistoryReadResult.Found(
                [image, new ClipboardHistoryItem("text", 4, DateTimeOffset.UtcNow)], "example"));

            var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            var list = Assert.IsType<ListBox>(root.GetControlFromPosition(0, 1));
            var header = Assert.IsType<TableLayoutPanel>(root.GetControlFromPosition(0, 0));
            var toolbar = Assert.IsType<TableLayoutPanel>(header.GetControlFromPosition(0, 2));
            var searchPanel = Assert.IsType<Panel>(toolbar.GetControlFromPosition(0, 0));
            var search = Assert.IsType<TextBox>(Assert.Single(searchPanel.Controls.Cast<Control>()));

            Assert.Equal(-1, list.SelectedIndex);

            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(search, [new KeyEventArgs(Keys.Down)]);
            Assert.Equal(0, list.SelectedIndex);

            list.SelectedIndex = 1;
            search.Text = "example.png";
            Assert.Equal(-1, list.SelectedIndex);

            ClipboardHistoryItem? pasted = null;
            form.ItemSelected += (_, args) => pasted = args.Item;
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(search, [new KeyEventArgs(Keys.Enter)]);
            Assert.Same(image, pasted);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClickingImagePastesAndMenuProvidesImageActions(bool isFile)
    {
        RunSta(() =>
        {
            using var form = new ClipboardHistoryPickerForm();
            var image = ClipboardHistoryItem.FromImage(new ImageClip
            {
                Id = Guid.NewGuid().ToString("N"),
                FileName = "example.png",
                ContentType = "image/png",
                CreatedUtc = DateTimeOffset.UtcNow,
                IsFile = isFile
            });
            var text = new ClipboardHistoryItem("text", 4, DateTimeOffset.UtcNow);
            form.ShowResult(ClipboardHistoryReadResult.Found([image, text], "example"));
            var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            var list = Assert.IsType<ListBox>(root.GetControlFromPosition(0, 1));
            _ = list.Handle;
            ClipboardHistoryItemSelectedEventArgs? result = null;
            form.ItemSelected += (_, args) => result = args;
            var mouseClick = typeof(Control).GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var imagePoint = list.GetItemRectangle(0).Location;

            mouseClick.Invoke(list, [new MouseEventArgs(MouseButtons.Left, 1, imagePoint.X + 2, imagePoint.Y + 2, 0)]);
            Assert.Equal(0, list.SelectedIndex);
            Assert.Same(image, result!.Item);
            Assert.Equal(ClipboardHistoryAction.Default, result.Action);

            result = null;
            var getMenuBounds = typeof(ClipboardHistoryPickerForm)
                .GetMethod("GetImageMenuBounds", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var menuBounds = (Rectangle)getMenuBounds.Invoke(form, [list.GetItemRectangle(0)])!;
            Assert.True(list.GetItemRectangle(0).Contains(menuBounds));
            Assert.False(menuBounds.Contains(imagePoint.X + 2, imagePoint.Y + 2));
            var createMenu = typeof(ClipboardHistoryPickerForm)
                .GetMethod("CreateImageMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using var menu = Assert.IsType<ContextMenuStrip>(createMenu.Invoke(form, [image.Image]));
            Assert.Equal(isFile, menu.Items.Cast<ToolStripItem>().Any(item => item.Text == "Paste file"));
            var pastePath = Assert.Single(menu.Items.Cast<ToolStripItem>(), item => item.Text == "Paste temporary path");
            pastePath.PerformClick();
            Assert.Same(image, result!.Item);
            Assert.Equal(ClipboardHistoryAction.PastePath, result.Action);

            result = null;
            var textPoint = list.GetItemRectangle(1).Location;
            mouseClick.Invoke(list, [new MouseEventArgs(MouseButtons.Left, 1, textPoint.X + 2, textPoint.Y + 2, 0)]);
            Assert.Same(text, result!.Item);
            Assert.Equal(ClipboardHistoryAction.Default, result.Action);
        });
    }

    [Theory]
    [InlineData("Paste temporary path", "PastePath")]
    [InlineData("Save as...", "SaveAs")]
    [InlineData("Paste image", "PasteImage")]
    [InlineData("Paste file", "PasteFile")]
    public void VisibleImageMenuDispatchesActionBeforeItIsDisposed(string label, string action)
    {
        RunSta(() =>
        {
            using var form = new ClipboardHistoryPickerForm();
            var image = ClipboardHistoryItem.FromImage(new ImageClip
            {
                Id = Guid.NewGuid().ToString("N"),
                FileName = "example.png",
                ContentType = "image/png",
                CreatedUtc = DateTimeOffset.UtcNow,
                IsFile = true
            });
            form.ShowResult(ClipboardHistoryReadResult.Found([image], "example"));
            var root = Assert.IsType<TableLayoutPanel>(form.Controls[0]);
            var list = Assert.IsType<ListBox>(root.GetControlFromPosition(0, 1));
            list.SelectedIndex = 0;
            ClipboardHistoryItemSelectedEventArgs? result = null;
            form.ItemSelected += (_, args) => result = args;
            var showMenu = typeof(ClipboardHistoryPickerForm)
                .GetMethod("ShowImageMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using var menu = Assert.IsType<ContextMenuStrip>(
                showMenu.Invoke(form, [image.Image, Point.Empty]));
            Assert.True(menu.Visible);

            var item = Assert.Single(menu.Items.Cast<ToolStripItem>(), item => item.Text == label);
            item.PerformClick();

            Assert.NotNull(result);
            Assert.Same(image, result.Item);
            Assert.Equal(Enum.Parse<ClipboardHistoryAction>(action), result.Action);
            Assert.False(menu.Visible);
            Application.DoEvents();
            Assert.True(menu.IsDisposed);
        });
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

    private static double Contrast(Color first, Color second)
    {
        static double Luminance(Color color)
        {
            static double Linear(byte value)
            {
                var channel = value / 255d;
                return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private sealed class UnusedSecretStore : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException();
    }
}
