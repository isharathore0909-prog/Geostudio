using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GeoStudio.Viewer3D
{
    public sealed class Viewer3DServer : IDisposable
    {
        private static Viewer3DServer? _instance;
        private static readonly object _instLock = new();

        private readonly HttpListener _listener;
        private readonly CancellationTokenSource _cts = new();

        public int Port { get; }
        public string BaseUrl => ProjectPaths.Urls.Viewer3DServerBase(Port);

        private Viewer3DServer()
        {
            Port = FindFreePort();
            _listener = new HttpListener();
            _listener.Prefixes.Add(ProjectPaths.Urls.Viewer3DServerPrefix(Port));
            _listener.Start();
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public static Viewer3DServer EnsureStarted()
        {
            if (_instance != null) return _instance;
            lock (_instLock)
            {
                _instance ??= new Viewer3DServer();
                return _instance;
            }
        }

        private static int FindFreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener.IsListening)
            {
                try
                {
                    var ctx = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(ctx), ct);
                }
                catch { break; }
            }
        }

        private void HandleRequest(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            res.Headers["Access-Control-Allow-Origin"] = "*";

            try
            {
                string route = req.Url?.AbsolutePath ?? "/";
                string filePath = req.QueryString["path"] ?? "";

                if (route == "/api/meta")
                    WriteJson(res, BuildMetadata(filePath));
                else if (route == "/api/dem/tile")
                    HandleDemTile(req, res, filePath);
                else if (route == "/api/dem/rgb")
                    HandleDemRgb(req, res, filePath);
                else if (route == "/api/pc/batch")
                    HandlePointBatch(req, res, filePath);
                else if (route == "/api/file/range")
                    HandleRangeRequest(req, res, filePath);
                else
                    res.StatusCode = 404;
            }
            catch (Exception ex)
            {
                res.StatusCode = 500;
                byte[] msg = Encoding.UTF8.GetBytes(ex.Message);
                res.OutputStream.Write(msg, 0, msg.Length);
            }
            finally
            {
                try { res.Close(); } catch { }
            }
        }

        private static object BuildMetadata(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("Dataset not found", filePath);

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is ".las" or ".laz")
            {
                var pc = PointCloudStreamProvider.GetMetadata(filePath);
                return new { kind = "pointcloud", data = pc };
            }

            var dem = DemTileProvider.GetMetadata(filePath);
            return new { kind = "terrain", data = dem };
        }

        private static void HandleDemTile(HttpListenerRequest req, HttpListenerResponse res, string path)
        {
            int xOff = int.TryParse(req.QueryString["xOff"], out var a) ? a : 0;
            int yOff = int.TryParse(req.QueryString["yOff"], out var b) ? b : 0;
            int xSize = int.TryParse(req.QueryString["xSize"], out var c) ? c : 0;
            int ySize = int.TryParse(req.QueryString["ySize"], out var d) ? d : 0;
            int outW = int.TryParse(req.QueryString["outW"], out var e) ? e : 256;
            int outH = int.TryParse(req.QueryString["outH"], out var f) ? f : 256;

            float[] data = DemTileProvider.ReadTileFloat32(path, xOff, yOff, xSize, ySize, outW, outH);
            byte[] bytes = new byte[data.Length * 4];
            Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
            res.ContentType = "application/octet-stream";
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }

        private static void HandleDemRgb(HttpListenerRequest req, HttpListenerResponse res, string path)
        {
            int xOff = int.TryParse(req.QueryString["xOff"], out var a) ? a : 0;
            int yOff = int.TryParse(req.QueryString["yOff"], out var b) ? b : 0;
            int xSize = int.TryParse(req.QueryString["xSize"], out var c) ? c : 0;
            int ySize = int.TryParse(req.QueryString["ySize"], out var d) ? d : 0;
            int outW = int.TryParse(req.QueryString["outW"], out var e) ? e : 256;
            int outH = int.TryParse(req.QueryString["outH"], out var f) ? f : 256;

            byte[]? rgb = DemTileProvider.ReadTileRgb(path, xOff, yOff, xSize, ySize, outW, outH);
            if (rgb == null) { res.StatusCode = 204; return; }
            res.ContentType = "application/octet-stream";
            res.ContentLength64 = rgb.Length;
            res.OutputStream.Write(rgb, 0, rgb.Length);
        }

        private static void HandlePointBatch(HttpListenerRequest req, HttpListenerResponse res, string path)
        {
            ulong start = ulong.TryParse(req.QueryString["start"], out var s) ? s : 0;
            int maxPts = int.TryParse(req.QueryString["maxPoints"], out var m) ? m : 1500000;

            byte[] bytes = PointCloudStreamProvider.ReadPointBatchBinary(path, start, maxPts);
            res.ContentType = "application/octet-stream";
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }

        private static void HandleRangeRequest(HttpListenerRequest req, HttpListenerResponse res, string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long total = fs.Length;
            string? rangeHdr = req.Headers["Range"];
            long start = 0, end = total - 1;

            if (!string.IsNullOrEmpty(rangeHdr) && rangeHdr.StartsWith("bytes="))
            {
                var parts = rangeHdr[6..].Split('-');
                if (long.TryParse(parts[0], out var s)) start = s;
                if (parts.Length > 1 && long.TryParse(parts[1], out var e)) end = Math.Min(e, total - 1);
                res.StatusCode = 206;
                res.Headers["Content-Range"] = $"bytes {start}-{end}/{total}";
            }

            long len = Math.Max(0, end - start + 1);
            res.ContentType = "application/octet-stream";
            res.ContentLength64 = len;
            fs.Seek(start, SeekOrigin.Begin);

            byte[] buf = new byte[65536];
            long rem = len;
            while (rem > 0)
            {
                int read = fs.Read(buf, 0, (int)Math.Min(buf.Length, rem));
                if (read <= 0) break;
                res.OutputStream.Write(buf, 0, read);
                rem -= read;
            }
        }

        private static void WriteJson(HttpListenerResponse res, object obj)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(obj);
            res.ContentType = "application/json";
            res.ContentLength64 = json.Length;
            res.OutputStream.Write(json, 0, json.Length);
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
        }
    }
}
