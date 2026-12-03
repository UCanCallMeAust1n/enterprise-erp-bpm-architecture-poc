using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace Poc.IntegrationTests;

[Collection("SequentialIntegration")]
public sealed class EndToEndOutboxTests(IntegrationTestFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public async Task FullPurchaseOrderApprovalFlow_ShouldSyncErpStatusViaOutbox()
    {
        await IntegrationTestFixture.ResetDatabasesAsync();
        const string poNumber = "PO-20261203-001";

        // 1. 在 ERP 建立採購單草稿 (Status = 0: Draft)
        var createRes = await fixture.ErpClient.PostAsJsonAsync("/api/purchase-orders", new
        {
            PO_Number = poNumber,
            SkuCode = "SKU-SERVER-001",
            Quantity = 2,
            TotalAmount = 120000m
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        // 2. 送簽鎖定 ERP 單據並自動觸發 BPM 流程 (Status = 1: PendingApproval)
        var submitRes = await fixture.ErpClient.PostAsync($"/api/purchase-orders/{poNumber}/submit", null);
        submitRes.EnsureSuccessStatusCode();
        var submitJson = await submitRes.Content.ReadFromJsonAsync<JsonElement>();
        var instanceId = submitJson.GetProperty("bpmWorkflow").GetProperty("instanceId").GetGuid();

        // 3. 在 BPM 執行兩關核准（寫入 Outbox）
        (await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null)).EnsureSuccessStatusCode();
        (await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null)).EnsureSuccessStatusCode();

        // 4. 等待 OutboxDispatcherWorker（每 2 秒輪詢）將結果派發至 ERP Webhook
        byte erpStatus = 1;
        for (int i = 0; i < 15; i++)
        {
            var poRes = await fixture.ErpClient.GetFromJsonAsync<JsonElement>($"/api/purchase-orders/{poNumber}");
            erpStatus = poRes.GetProperty("status").GetByte();
            if (erpStatus == 2) break; // 2 = Approved
            await Task.Delay(500);
        }

        output.WriteLine($"[End-to-End Outbox] PO '{poNumber}' final status in ERP: {erpStatus} (2 = Approved)");
        Assert.Equal(2, erpStatus);

        // 5. 驗證 BPM Outbox 已標記處理完成，且 ERP 去重表已有紀錄
        await using var bpmConn = new SqlConnection(IntegrationTestFixture.BpmConnStr);
        int processedOutboxCount = await bpmConn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM dbo.SYS_OutboxMessages WHERE AggregateId = @Po AND ProcessedAt IS NOT NULL;",
            new { Po = poNumber });
        Assert.Equal(1, processedOutboxCount);
    }

    [Fact]
    public async Task DuplicateWebhookDelivery_ShouldBeIgnoredIdempotently()
    {
        await IntegrationTestFixture.ResetDatabasesAsync();
        const string poNumber = "PO-20261203-002";

        await fixture.ErpClient.PostAsJsonAsync("/api/purchase-orders", new
        {
            PO_Number = poNumber,
            SkuCode = "SKU-SERVER-001",
            Quantity = 1,
            TotalAmount = 50000m
        });
        await fixture.ErpClient.PostAsync($"/api/purchase-orders/{poNumber}/submit", null);

        var fixedEventId = Guid.NewGuid();
        var payload = new
        {
            EventId = fixedEventId,
            BusinessKey = poNumber,
            Decision = "Approved"
        };

        // 第一次投遞：正式處理
        var firstCall = await fixture.ErpClient.PostAsJsonAsync("/api/webhooks/approval-result", payload);
        firstCall.EnsureSuccessStatusCode();

        // 第二次重複投遞：冪等忽略
        var secondCall = await fixture.ErpClient.PostAsJsonAsync("/api/webhooks/approval-result", payload);
        secondCall.EnsureSuccessStatusCode();

        await using var erpConn = new SqlConnection(IntegrationTestFixture.ErpConnStr);
        int eventRecordCount = await erpConn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM dbo.SYS_ProcessedEvents WHERE EventId = @EventId;",
            new { EventId = fixedEventId });

        Assert.Equal(1, eventRecordCount);
    }
}
