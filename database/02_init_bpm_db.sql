SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT * FROM sys.databases WHERE name = 'PocBpmDb')
BEGIN
    CREATE DATABASE PocBpmDb;
END
GO

USE PocBpmDb;
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID('dbo.BPM_ProcessInstances', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.BPM_ProcessInstances (
        InstanceId UNIQUEIDENTIFIER PRIMARY KEY DEFAULT NEWID(),
        ProcessCode VARCHAR(50) NOT NULL,
        BusinessKey VARCHAR(30) NOT NULL,
        FormSnapshotJson NVARCHAR(MAX) NOT NULL,
        CurrentStep INT NOT NULL DEFAULT 1,
        Status TINYINT NOT NULL DEFAULT 1, -- 1:Running, 2:Approved, 3:Rejected, 4:Recalled
        RowVer ROWVERSION NOT NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        UpdatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );

    CREATE INDEX IX_BPM_BusinessKey ON dbo.BPM_ProcessInstances(BusinessKey);
END
GO

IF OBJECT_ID('dbo.SYS_OutboxMessages', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SYS_OutboxMessages (
        EventId UNIQUEIDENTIFIER PRIMARY KEY,
        AggregateId VARCHAR(50) NOT NULL,
        EventType VARCHAR(100) NOT NULL,
        PayloadJson NVARCHAR(MAX) NOT NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        ProcessedAt DATETIME2 NULL,
        RetryCount INT NOT NULL DEFAULT 0,
        LastError NVARCHAR(500) NULL
    );
END
GO

-- 獨立檢查並建立篩選索引（確保資料表已存在時仍可補建索引）
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes 
    WHERE name = 'IX_Outbox_Unprocessed' 
      AND object_id = OBJECT_ID('dbo.SYS_OutboxMessages')
)
BEGIN
    CREATE INDEX IX_Outbox_Unprocessed ON dbo.SYS_OutboxMessages(CreatedAt)
    WHERE ProcessedAt IS NULL;
END
GO
