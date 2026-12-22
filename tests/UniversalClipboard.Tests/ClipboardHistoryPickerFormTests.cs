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
            var footer = Assert.IsType<Label>(root.GetControlFromPosition(0, 4));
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
    public void ImageActionsRequireExplicitSelectionAndClearForText()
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
            var hint = Assert.IsType<Label>(root.GetControlFromPosition(0, 4));
            var header = Assert.IsType<TableLayoutPanel>(root.GetControlFromPosition(0, 0));
            var toolbar = Assert.IsType<TableLayoutPanel>(header.GetControlFromPosition(0, 2));
            var searchPanel = Assert.IsType<Panel>(toolbar.GetControlFromPosition(0, 0));
            var search = Assert.IsType<TextBox>(Assert.Single(searchPanel.Controls.Cast<Control>()));

            Assert.Equal(-1, list.SelectedIndex);
            Assert.DoesNotContain("temporary", hint.Text);

            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(search, [new KeyEventArgs(Keys.Down)]);
            Assert.Equal(0, list.SelectedIndex);
            Assert.Contains("temporary", hint.Text);

            list.SelectedIndex = 1;
            Assert.DoesNotContain("temporary", hint.Text);
            search.Text = "example.png";
            Assert.Equal(-1, list.SelectedIndex);
            Assert.DoesNotContain("temporary", hint.Text);

            ClipboardHistoryItem? pasted = null;
            form.ItemSelected += (_, args) => pasted = args.Item;
            typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(search, [new KeyEventArgs(Keys.Enter)]);
            Assert.Same(image, pasted);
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
