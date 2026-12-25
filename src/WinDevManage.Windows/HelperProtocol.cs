using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace WinDevManage.Windows;

public sealed class HelperRequest
{
    public string Token { get; set; } = "";
    public string Op { get; set; } = "";
    public string? InstanceId { get; set; }
    public string? PublishedInf { get; set; }
    public string? Path { get; set; }
    public string? Payload { get; set; }
}

public sealed class HelperResponse
{
    public bool Ok { get; set; }
    public int ExitCode { get; set; }
    public string? Error { get; set; }
    public string? Payload { get; set; }
}

public sealed class HelperClient : IDisposable
{
    private readonly string _token = Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private readonly string _jobDir;
    private Process? _process;
    private int _seq;

    public HelperClient()
    {
        _jobDir = Path.Combine(Path.GetTempPath(), "WinDevManage-helper-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_jobDir);
    }

    public bool IsConnected => _process is { HasExited: false };

    public bool TryStart(out string? error)
    {
        error = null;
        if (!File.Exists(AppPaths.HelperPath))
        {
            error = "ヘルパーが見つからない";
            return false;
        }

        try
        {
            _process = Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.HelperPath,
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"--job \"{_jobDir}\" --token {_token} --ttl 120"
            });
        }
        catch (Exception ex)
        {
            error = "昇格拒否: " + ex.Message;
            return false;
        }

        var ready = Path.Combine(_jobDir, "ready");
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(ready))
            {
                return true;
            }

            if (_process is { HasExited: true })
            {
                error = "ヘルパーが終了した";
                return false;
            }

            Thread.Sleep(100);
        }

        error = "ヘルパーの準備が完了しない";
        return false;
    }

    public HelperResponse Send(HelperRequest request)
    {
        if (_process is null)
        {
            return new HelperResponse { Ok = false, Error = "ヘルパー未接続" };
        }

        request.Token = _token;
        var id = Interlocked.Increment(ref _seq).ToString("D4");
        var reqPath = Path.Combine(_jobDir, id + ".req.json");
        var resPath = Path.Combine(_jobDir, id + ".res.json");
        File.WriteAllText(reqPath, JsonSerializer.Serialize(request), Encoding.UTF8);

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(resPath))
            {
                var json = File.ReadAllText(resPath, Encoding.UTF8);
                TryDelete(reqPath);
                TryDelete(resPath);
                return JsonSerializer.Deserialize<HelperResponse>(json) ?? new HelperResponse { Ok = false, Error = "応答を解釈できない" };
            }

            if (_process.HasExited)
            {
                return new HelperResponse { Ok = false, Error = "ヘルパーが終了した" };
            }

            Thread.Sleep(50);
        }

        return new HelperResponse { Ok = false, Error = "ヘルパー応答なし" };
    }

    public void Dispose()
    {
        try
        {
            if (IsConnected)
            {
                Send(new HelperRequest { Op = "quit" });
                _process?.WaitForExit(3000);
            }
        }
        catch
        {
            // ignored
        }

        if (_process is { HasExited: false })
        {
            try { _process.Kill(entireProcessTree: true); } catch { /* ignored */ }
        }

        _process?.Dispose();
        try { Directory.Delete(_jobDir, recursive: true); } catch { /* ignored */ }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* ignored */ }
    }
}
