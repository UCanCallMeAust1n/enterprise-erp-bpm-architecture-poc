IF NOT EXISTS (SELECT * FROM sys.databases WHERE name = 'PocErpDb')
BEGIN
    CREATE DATABASE PocErpDb;
END
GO

USE PocErpDb;
GO

IF OBJECT_ID('dbo.ERP_Inventories', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ERP_Inventories (
        SkuCode VARCHAR(50) PRIMARY KEY,
        ProductName NVARCHAR(100) NOT NULL,
        AvailableQty INT NOT NULL CONSTRAINT CK_Inventory_NonNegative CHECK (AvailableQty >= 0),
        RowVer ROWVERSION NOT NULL,
        UpdatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );

    -- 寫入測試種子資料（初始庫存 10，供後續 100 併發壓測使用）
    INSERT INTO dbo.ERP_Inventories (SkuCode, ProductName, AvailableQty)
    VALUES ('SKU-SERVER-001', N'企業級機架式伺服器', 10);
END
GO

IF OBJECT_ID('dbo.ERP_PurchaseOrders', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ERP_PurchaseOrders (
        PO_Id UNIQUEIDENTIFIER PRIMARY KEY DEFAULT NEWID(),
        PO_Number VARCHAR(30) NOT NULL UNIQUE,
        SkuCode VARCHAR(50) NOT NULL,
        Quantity INT NOT NULL CHECK (Quantity > 0),
        TotalAmount DECIMAL(18, 2) NOT NULL,
        Status TINYINT NOT NULL DEFAULT 0, -- 0:Draft, 1:PendingApproval, 2:Approved, 3:Rejected
        UpdatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
GO

IF OBJECT_ID('dbo.SYS_ProcessedEvents', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SYS_ProcessedEvents (
        EventId UNIQUEIDENTIFIER NOT NULL,
        ConsumerName VARCHAR(100) NOT NULL,
        ProcessedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_SYS_ProcessedEvents PRIMARY KEY (EventId, ConsumerName)
    );
END
GO
