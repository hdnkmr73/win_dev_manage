using System.Text;
using System.Text.Json;
using WinDevManage.Core;
using WinDevManage.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var jobDir = GetArg(args, "--job");
        var token = GetArg(args, "--token");
        var ttlText = GetArg(args, "--ttl") ?? "120";
        if (string.IsNullOrWhiteSpace(jobDir) || string.IsNullOrWhiteSpace(token) || !int.TryParse(ttlText, out var ttl) || ttl is < 5 or > 300)
        {
            return 2;
        }

        Directory.CreateDirectory(jobDir);
        File.WriteAllText(Path.Combine(jobDir, "ready"), "1");
        var deadline = DateTime.UtcNow.AddSeconds(ttl);
        var pnp = new PnpUtilClient();
        var dism = new DismDriverEnumerator();
        var setup = new SetupApiEnumerator();

        while (DateTime.UtcNow < deadline)
        {
            var requests = Directory.GetFiles(jobDir, "*.req.json").OrderBy(f => f).ToArray();
            if (requests.Length == 0)
            {
                Thread.Sleep(50);
                continue;
            }

            foreach (var reqPath in requests)
            {
                var resPathExisting = reqPath.Replace(".req.json", ".res.json", StringComparison.OrdinalIgnoreCase);
                if (File.Exists(resPathExisting))
                {
                    continue;
                }

                HelperResponse response;
                var quit = false;
                try
                {
                    var json = File.ReadAllText(reqPath, Encoding.UTF8);
                    var request = JsonSerializer.Deserialize<HelperRequest>(json) ?? new HelperRequest();
                    if (!string.Equals(request.Token, token, StringComparison.Ordinal))
                    {
                        response = new HelperResponse { Ok = false, Error = "トークン不一致" };
                    }
                    else if (string.Equals(request.Op, "quit", StringComparison.OrdinalIgnoreCase))
                    {
                        response = new HelperResponse { Ok = true };
                        quit = true;
                    }
                    else
                    {
                        response = Handle(request, pnp, dism, setup);
                    }
                }
                catch (Exception ex)
                {
                    response = new HelperResponse { Ok = false, Error = ex.Message };
                }

                var resPath = reqPath.Replace(".req.json", ".res.json", StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(resPath, JsonSerializer.Serialize(response), Encoding.UTF8);
                if (quit)
                {
                    return 0;
                }
            }
        }

        return 0;
    }

    private static HelperResponse Handle(HelperRequest request, PnpUtilClient pnp, DismDriverEnumerator dism, SetupApiEnumerator setup)
    {
        switch (request.Op)
        {
            case "enum-drivers":
            {
                var result = dism.Enumerate();
                return result.Ok
                    ? new HelperResponse { Ok = true, Payload = JsonSerializer.Serialize(result.Packages) }
                    : new HelperResponse { Ok = false, Error = result.Error };
            }
            case "enum-driver-files":
            {
                var result = pnp.EnumerateDriverFiles();
                return result.Ok
                    ? new HelperResponse { Ok = true, Payload = JsonSerializer.Serialize(result.Files) }
                    : new HelperResponse { Ok = false, Error = result.Error };
            }
            case "remove-device":
            {
                if (!InfNames.IsSafeInstanceId(request.InstanceId) || !IsKnownInstance(setup, request.InstanceId!))
                {
                    return new HelperResponse { Ok = false, Error = "列挙で確定した単一ID以外は受け付けない" };
                }

                var run = pnp.Run("/remove-device", request.InstanceId!);
                return new HelperResponse { Ok = run.ExitCode == 0, ExitCode = run.ExitCode, Payload = run.StdOut, Error = run.StdErr };
            }
            case "export-driver":
            {
                if (!InfNames.IsPublishedInf(request.PublishedInf) || string.IsNullOrWhiteSpace(request.Path))
                {
                    return new HelperResponse { Ok = false, Error = "公開INF名と退避先が必要" };
                }

                Directory.CreateDirectory(request.Path);
                var run = pnp.Run("/export-driver", request.PublishedInf!, request.Path);
                return new HelperResponse { Ok = run.ExitCode == 0, ExitCode = run.ExitCode, Payload = run.StdOut, Error = run.StdErr };
            }
            case "delete-driver":
            {
                if (!InfNames.IsPublishedInf(request.PublishedInf) || !IsKnownPublishedInf(dism, request.PublishedInf!))
                {
                    return new HelperResponse { Ok = false, Error = "列挙で確定した公開INF名以外は受け付けない" };
                }

                var run = pnp.Run("/delete-driver", request.PublishedInf!);
                return new HelperResponse { Ok = run.ExitCode == 0, ExitCode = run.ExitCode, Payload = run.StdOut, Error = run.StdErr };
            }
            case "add-driver":
            {
                if (string.IsNullOrWhiteSpace(request.Path) || !File.Exists(request.Path) || !request.Path.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                {
                    return new HelperResponse { Ok = false, Error = "INFパスが不正" };
                }

                var run = pnp.Run("/add-driver", request.Path);
                return new HelperResponse { Ok = run.ExitCode == 0, ExitCode = run.ExitCode, Payload = run.StdOut, Error = run.StdErr };
            }
            case "scan-devices":
            {
                var run = pnp.Run("/scan-devices");
                return new HelperResponse { Ok = run.ExitCode == 0, ExitCode = run.ExitCode };
            }
            case "write-shared":
            {
                AppPaths.EnsureSharedDirectoryAcl();
                var store = new SharedProtectionStore(AppPaths.SharedDatabase);
                var entries = JsonSerializer.Deserialize<List<SharedProtectionEntry>>(request.Payload ?? "[]") ?? [];
                store.Write(entries);
                return new HelperResponse { Ok = true };
            }
            case "write-policy":
            {
                AppPaths.EnsureSharedDirectoryAcl();
                var store = new SharedProtectionStore(AppPaths.SharedDatabase);
                var policy = JsonSerializer.Deserialize<ReleasePolicy>(request.Payload ?? "{}") ?? new ReleasePolicy();
                store.WritePolicy(policy);
                return new HelperResponse { Ok = true };
            }
            case "free-space":
            {
                var path = string.IsNullOrWhiteSpace(request.Path) ? Path.GetPathRoot(Environment.SystemDirectory)! : request.Path;
                var free = PnpUtilClient.GetFreeBytes(path);
                return new HelperResponse { Ok = free >= 0, Payload = free.ToString() };
            }
            default:
                return new HelperResponse { Ok = false, Error = "未対応の操作" };
        }
    }

    private static bool IsKnownInstance(SetupApiEnumerator setup, string instanceId)
    {
        var all = setup.Enumerate(presentOnly: false);
        return all.Ok && all.Functions.Any(f => string.Equals(f.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsKnownPublishedInf(DismDriverEnumerator dism, string publishedInf)
    {
        var result = dism.Enumerate();
        return result.Ok && result.Packages.Any(p => string.Equals(p.PublishedInf, publishedInf, StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
