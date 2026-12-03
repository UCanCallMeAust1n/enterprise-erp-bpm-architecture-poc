using System.Text;
using Bpm.WebApi.Models;
using Bpm.WebApi.Repositories;
using Dapper;

namespace Bpm.WebApi.Workers;

public sealed class OutboxDispatcherWorker(
    IDbConnectionFactory connectionFactory,
    IHttpClientFactory httpClientFactory,
    ILogger<OutboxDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchPendingBatchAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error during Outbox polling cycle.");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task DispatchPendingBatchAsync(CancellationToken ct)
    {
        // 使用 UPDLOCK + READPAST 實現多實例無衝突佇列消費
        const string selectBatchSql = """
            SELECT TOP (5) EventId, AggregateId, EventType, PayloadJson, RetryCount
            FROM dbo.SYS_OutboxMessages WITH (UPDLOCK, READPAST)
            WHERE ProcessedAt IS NULL
              AND RetryCount < 5
            ORDER BY CreatedAt ASC;
            """;

        const string markProcessedSql = """
            UPDATE dbo.SYS_OutboxMessages
            SET ProcessedAt = SYSUTCDATETIME(),
                LastError = NULL
            WHERE EventId = @EventId;
            """;

        const string markFailedSql = """
            UPDATE dbo.SYS_OutboxMessages
            SET RetryCount = RetryCount + 1,
                LastError = @LastError
            WHERE EventId = @EventId;
            """;

        using var conn = connectionFactory.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();

        var messages = (await conn.QueryAsync<OutboxMessageEntity>(selectBatchSql, transaction: tx)).ToList();
        if (messages.Count == 0)
        {
            tx.Commit();
            return;
        }

        var erpClient = httpClientFactory.CreateClient("ErpClient");

        foreach (var msg in messages)
        {
            try
            {
                using var content = new StringContent(msg.PayloadJson, Encoding.UTF8, "application/json");
                var response = await erpClient.PostAsync("/api/webhooks/approval-result", content, ct);

                if (response.IsSuccessStatusCode)
                {
                    await conn.ExecuteAsync(markProcessedSql, new { msg.EventId }, transaction: tx);
                    logger.LogInformation("Outbox event {EventId} dispatched to ERP successfully.", msg.EventId);
                }
                else
                {
                    var error = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
                    await conn.ExecuteAsync(markFailedSql, new { msg.EventId, LastError = error }, transaction: tx);
                    logger.LogWarning("Outbox event {EventId} failed: {Error}", msg.EventId, error);
                }
            }
            catch (Exception ex)
            {
                var truncatedError = ex.Message.Length > 450 ? ex.Message[..450] : ex.Message;
                await conn.ExecuteAsync(markFailedSql, new { msg.EventId, LastError = truncatedError }, transaction: tx);
                logger.LogWarning("Outbox event {EventId} unreachable: {Error}", msg.EventId, truncatedError);
            }
        }

        tx.Commit();
    }
}
