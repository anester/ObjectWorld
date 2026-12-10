using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace ObjectWorld.Extensions.Browser.Tests;

/// <summary>
/// Runs code on its own STA thread with a Win32 message loop, the way WebView2 needs: a plain hidden
/// top-level window is the parent, and async continuations come back to the same thread.
/// </summary>
internal sealed class Win32Thread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = [];

    public static T Run<T>(Func<IntPtr, Task<T>> work, TimeSpan timeout)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var context = new Win32Thread();
            SetSynchronizationContext(context);
            var parent = CreateWindowExW(0, "STATIC", "ObjectWorld browser test", 0x80000000 /* WS_POPUP */, 0, 0, 800, 600, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            try
            {
                var task = work(parent);
                var deadline = DateTime.UtcNow + timeout;
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                    context.Pump();
                if (!task.IsCompleted)
                    throw new TimeoutException("The browser test did not finish in time.");
                result = task.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                DestroyWindow(parent);
            }
        });
        if (OperatingSystem.IsWindows())
            thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            throw new AggregateException(error);
        return result;
    }

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    private void Pump()
    {
        while (PeekMessageW(out var msg, IntPtr.Zero, 0, 0, 1 /* PM_REMOVE */))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        while (_queue.TryTake(out var item))
            item.Item1(item.Item2);
        Thread.Sleep(5);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);
}

/// <summary>Serves fixed pages on 127.0.0.1 at a free port (Spec 11 §4: tests never browse the internet).</summary>
internal sealed class LoopbackSite : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, (string Type, string Body)> _pages;

    public LoopbackSite(Dictionary<string, (string Type, string Body)> pages)
    {
        _pages = pages;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Root = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(Root);
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public string Root { get; }

    public static string Html(string title, string body = "") => $"<!doctype html><html><head><title>{title}</title></head><body>{body}</body></html>";

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            var path = context.Request.Url!.AbsolutePath;
            if (_pages.TryGetValue(path, out var page))
            {
                var bytes = Encoding.UTF8.GetBytes(page.Body);
                context.Response.ContentType = page.Type;
                if (page.Type == "application/octet-stream")
                    context.Response.AddHeader("Content-Disposition", "attachment; filename=\"data.bin\"");
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
            }
            else
                context.Response.StatusCode = 404;
            context.Response.Close();
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
    }
}
