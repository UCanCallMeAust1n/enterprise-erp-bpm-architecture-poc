using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Poc.IntegrationTests;

[Collection("SequentialIntegration")]
public sealed class InventoryConcurrencyTests(IntegrationTestFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public async Task DeductStock_100ConcurrentRequests_ShouldPreventOverselling()
    {
        // Arrange: 重設 SKU-SERVER-001 初始庫存為 10
        await IntegrationTestFixture.ResetDatabasesAsync();
        const int initialStock = 10;
        const int concurrentRequests = 100;

        var sw = Stopwatch.StartNew();

        // Act: 同時發起 100 個扣減 1 單位的 HTTP 請求
        var tasks = Enumerable.Range(0, concurrentRequests)
            .Select(_ => fixture.ErpClient.PostAsJsonAsync(
                "/api/inventories/SKU-SERVER-001/deduct",
                new { Quantity = 1 }))
            .ToArray();

        var responses = await Task.WhenAll(tasks);
        sw.Stop();

        // Assert: 統計狀態碼分佈
        int okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        int insufficientCount = responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        int conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);
        int serverErrorCount = responses.Count(r => (int)r.StatusCode >= 500);

        await using var conn = new SqlConnection(IntegrationTestFixture.ErpConnStr);
        int finalStock = await conn.QuerySingleAsync<int>(
            "SELECT AvailableQty FROM dbo.ERP_Inventories WHERE SkuCode = 'SKU-SERVER-001';");

        output.WriteLine($"[Concurrency Benchmark] Total Requests: {concurrentRequests}, Elapsed: {sw.ElapsedMilliseconds} ms");
        output.WriteLine($"200 OK (Deducted): {okCount} | 422 Insufficient: {insufficientCount} | 409 Conflict: {conflictCount} | Final Stock: {finalStock}");

        Assert.Equal(0, serverErrorCount);
        Assert.Equal(initialStock, okCount);
        Assert.Equal(concurrentRequests - initialStock, insufficientCount + conflictCount);
        Assert.Equal(0, finalStock);
    }
}
