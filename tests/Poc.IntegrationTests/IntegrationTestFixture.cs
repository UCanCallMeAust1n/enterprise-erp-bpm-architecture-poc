using System.Diagnostics;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Poc.IntegrationTests;

[CollectionDefinition("SequentialIntegration")]
public sealed class SequentialIntegrationCollection : ICollectionFixture<IntegrationTestFixture>;

public sealed class IntegrationTestFixture : IAsyncLifetime
{
    private Process? _erpProcess;
    private Process? _bpmProcess;
    private readonly StringBuilder _erpErr = new();
    private readonly StringBuilder _bpmErr = new();

    public const string ErpBaseUrl = "http://localhost:5001";
    public const string BpmBaseUrl = "http://localhost:5002";

    public const string ErpConnStr = "Server=localhost,1433;Database=PocErpDb;User Id=sa;Password=YourStrong!Password123;TrustServerCertificate=True;";
    public const string BpmConnStr = "Server=localhost,1433;Database=PocBpmDb;User Id=sa;Password=YourStrong!Password123;TrustServerCertificate=True;";

    public HttpClient ErpClient { get; } = new() { BaseAddress = new Uri(ErpBaseUrl), Timeout = TimeSpan.FromSeconds(10) };
    public HttpClient BpmClient { get; } = new() { BaseAddress = new Uri(BpmBaseUrl), Timeout = TimeSpan.FromSeconds(10) };

    public async Task InitializeAsync()
    {
        var repoRoot = FindRepositoryRoot();
        var erpCsproj = Path.Combine(repoRoot, "backend", "Erp.WebApi", "Erp.WebApi.csproj");
        var bpmCsproj = Path.Combine(repoRoot, "backend", "Bpm.WebApi", "Bpm.WebApi.csproj");

        _erpProcess = StartApiProcess(erpCsproj, ErpBaseUrl, _erpErr);
        _bpmProcess = StartApiProcess(bpmCsproj, BpmBaseUrl, _bpmErr);

        await WaitUntilHealthyAsync(ErpClient, "/swagger/v1/swagger.json", _erpProcess, _erpErr);
        await WaitUntilHealthyAsync(BpmClient, "/swagger/v1/swagger.json", _bpmProcess, _bpmErr);
    }

    public Task DisposeAsync()
    {
        StopProcess(_bpmProcess);
        StopProcess(_erpProcess);
        ErpClient.Dispose();
        BpmClient.Dispose();
        return Task.CompletedTask;
    }

    public static async Task ResetDatabasesAsync()
    {
        await using (var erpConn = new SqlConnection(ErpConnStr))
        {
            await erpConn.ExecuteAsync("""
                DELETE FROM dbo.SYS_ProcessedEvents;
                DELETE FROM dbo.ERP_PurchaseOrders;
                UPDATE dbo.ERP_Inventories SET AvailableQty = 10, UpdatedAt = SYSUTCDATETIME() WHERE SkuCode = 'SKU-SERVER-001';
                """);
        }

        await using (var bpmConn = new SqlConnection(BpmConnStr))
        {
            await bpmConn.ExecuteAsync("""
                DELETE FROM dbo.SYS_OutboxMessages;
                DELETE FROM dbo.BPM_ProcessInstances;
                """);
        }
    }

    private static Process StartApiProcess(string csprojPath, string url, StringBuilder errorBuffer)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"run --project \"{csprojPath}\" --no-build --no-launch-profile --urls {url}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        // 強制設定為 Development，確保 UseSwagger() 端點正常掛載
        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";

        var process = new Process { StartInfo = psi };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) errorBuffer.AppendLine(e.Data);
        };

        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start {csprojPath}");
        }

        process.BeginErrorReadLine();
        return process;
    }

    private static async Task WaitUntilHealthyAsync(
        HttpClient client,
        string probePath,
        Process process,
        StringBuilder errorBuffer)
    {
        for (int i = 0; i < 30; i++)
        {
            if (process.HasExited)
            {
                throw new InvalidOperationException(
                    $"Service at {client.BaseAddress} exited prematurely (Code {process.ExitCode}). Error: {errorBuffer}");
            }

            try
            {
                var res = await client.GetAsync(probePath);
                if (res.IsSuccessStatusCode) return;
            }
            catch
            {
                // 等待 Kestrel 綁定埠號
            }
            await Task.Delay(500);
        }

        throw new TimeoutException(
            $"Service at {client.BaseAddress} did not become ready within 15 seconds. StdErr: {errorBuffer}");
    }

    private static void StopProcess(Process? process)
    {
        if (process is { HasExited: false })
        {
            process.Kill(entireProcessTree: true);
            process.Dispose();
        }
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "backend", "EnterprisePoc.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing backend/EnterprisePoc.sln.");
    }
}
