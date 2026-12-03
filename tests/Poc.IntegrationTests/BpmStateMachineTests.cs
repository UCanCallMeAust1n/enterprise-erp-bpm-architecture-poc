using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Poc.IntegrationTests;

[Collection("SequentialIntegration")]
public sealed class BpmStateMachineTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task Recall_AfterStep1Approved_ShouldBeDeniedByStateMachine()
    {
        await IntegrationTestFixture.ResetDatabasesAsync();

        // 1. 啟動 BPM 流程 (Step 1, Running)
        var startRes = await fixture.BpmClient.PostAsJsonAsync("/api/workflows/start", new
        {
            ProcessCode = "PO_APPROVAL_V1",
            BusinessKey = "PO-TEST-STATE-01",
            FormSnapshot = new { Amount = 25000 }
        });
        startRes.EnsureSuccessStatusCode();
        var createdJson = await startRes.Content.ReadFromJsonAsync<JsonElement>();
        var instanceId = createdJson.GetProperty("instanceId").GetGuid();

        // 2. 核准第 1 關（推進至第 2 關）
        var step1Res = await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null);
        step1Res.EnsureSuccessStatusCode();

        // 3. 嘗試於第 2 關執行抽單（Recall），應被狀態機拒絕
        var recallRes = await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/recall", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, recallRes.StatusCode);
    }

    [Fact]
    public async Task Approve_OnAlreadyApprovedWorkflow_ShouldBeDeniedByStateMachine()
    {
        await IntegrationTestFixture.ResetDatabasesAsync();

        var startRes = await fixture.BpmClient.PostAsJsonAsync("/api/workflows/start", new
        {
            ProcessCode = "PO_APPROVAL_V1",
            BusinessKey = "PO-TEST-STATE-02",
            FormSnapshot = new { Amount = 80000 }
        });
        var createdJson = await startRes.Content.ReadFromJsonAsync<JsonElement>();
        var instanceId = createdJson.GetProperty("instanceId").GetGuid();

        // 連續核准兩關進入終態 Approved
        (await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null)).EnsureSuccessStatusCode();
        (await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null)).EnsureSuccessStatusCode();

        // 終態後再次操作必須回傳 422
        var duplicateApproveRes = await fixture.BpmClient.PostAsync($"/api/workflows/{instanceId}/approve", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicateApproveRes.StatusCode);
    }
}
