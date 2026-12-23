using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace Redacted_Client;

internal sealed class SkindexBrowser(Uri search) : NativeControlHost
{
    private CoreWebView2Controller? _controller;
    private CoreWebView2DownloadOperation? _download;
    private int _generation;
    internal event Action<string>? Status;
    internal event Action<string, byte[]>? SkinReady;

    internal static bool Allowed(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == "https" && url.IsDefaultPort &&
        url.UserInfo.Length == 0 && (url.IdnHost == "minecraftskins.com" ||
            url.IdnHost.EndsWith(".minecraftskins.com", StringComparison.OrdinalIgnoreCase));

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var host = base.CreateNativeControlCore(parent);
        int generation = ++_generation;
        Dispatcher.UIThread.Post(() => Initialize(host.Handle, generation));
        return host;
    }

    private async void Initialize(IntPtr handle, int generation)
    {
        if (generation != _generation) return;
        try
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Redacted Client", "SkindexBrowser");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: data);
            if (generation != _generation) return;
            var controller = await environment.CreateCoreWebView2ControllerAsync(handle);
            if (generation != _generation) { controller.Close(); return; }
            _controller = controller;
            var web = controller.CoreWebView2;
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.IsWebMessageEnabled = false;
            web.Settings.IsPasswordAutosaveEnabled = false;
            web.Settings.IsGeneralAutofillEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            web.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (e.IsUserInitiated && Allowed(e.Uri)) web.Navigate(e.Uri);
            };
            web.NavigationStarting += (_, e) => e.Cancel = !Allowed(e.Uri);
            web.NavigationCompleted += (_, e) =>
            {
                if (generation != _generation) return;
                Status?.Invoke(e.IsSuccess && e.HttpStatusCode < 400
                    ? "Select a skin and click Download on Skindex to preview it here."
                    : "If Skindex won’t load, open the search in your browser and import the PNG in Wardrobe.");
            };
            web.DownloadStarting += OnDownload;
            controller.IsVisible = true;
            Resize();
            web.Navigate(search.AbsoluteUri);
        }
        catch (Exception)
        {
            if (generation == _generation)
                Status?.Invoke("Embedded browsing is unavailable. Use Open in browser and import the PNG in Wardrobe.");
        }
    }

    private void OnDownload(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var op = e.DownloadOperation;
        e.Handled = true;
        const int limit = 1024 * 1024;
        if (!Allowed(op.Uri) || op.TotalBytesToReceive > limit || _download != null ||
            !(e.ResultFilePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || op.MimeType == "image/png"))
        {
            e.Cancel = true;
            Status?.Invoke("Only one Skindex skin PNG under 1 MB can be imported at a time.");
            return;
        }
        string title = Path.GetFileNameWithoutExtension(e.ResultFilePath);
        string temp = Path.Combine(Path.GetTempPath(), $"redacted-{Guid.NewGuid():N}.tmp");
        e.ResultFilePath = temp;
        _download = op;
        int generation = _generation;
        Status?.Invoke("Checking skin PNG…");
        op.BytesReceivedChanged += (_, _) => { if (op.BytesReceived > limit) op.Cancel(); };
        op.StateChanged += (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.InProgress) return;
            if (_download == op) _download = null;
            try
            {
                if (generation != _generation) return;
                if (op.State != CoreWebView2DownloadState.Completed || new FileInfo(temp).Length > limit)
                    throw new InvalidDataException();
                var bytes = File.ReadAllBytes(temp);
                if (SkinTexture.Decode(bytes) == null) throw new InvalidDataException();
                SkinReady?.Invoke(title, bytes);
            }
            catch (Exception) { Status?.Invoke("Couldn’t load that download. Choose a 64×64 or 64×32 skin PNG."); }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        };
    }

    internal void Back()
    {
        if (_controller?.CoreWebView2 is { CanGoBack: true } web) web.GoBack();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        Resize();
        return result;
    }

    private void Resize()
    {
        if (_controller == null) return;
        var size = PixelSize.FromSize(Bounds.Size, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, size.Width, size.Height);
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _generation++;
        _download?.Cancel();
        _download = null;
        _controller?.Close();
        _controller = null;
        base.DestroyNativeControlCore(control);
    }
}
