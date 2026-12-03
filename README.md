# Enterprise ERP / BPM Architecture PoC

A full-stack Proof-of-Concept demonstrating **service boundary isolation**, **high-concurrency optimistic locking**, **explicit workflow state machines**, and **Transactional Outbox eventual consistency** between an ERP core service and a BPM approval engine.

Built with **.NET 8 (LTS)**, **Dapper**, **MS SQL Server 2022**, and **Angular**, designed to address real-world data consistency and locking bottlenecks in enterprise systems.

---

## 1. System Architecture & Service Boundaries

The solution enforces strict physical isolation between the **ERP Domain (`Erp.WebApi`)** and the **BPM Domain (`Bpm.WebApi`)**:
- **Zero Shared Libraries / Zero Cross-DB Queries**: Each service owns its dedicated database (`PocErpDb` and `PocBpmDb`) and communicates exclusively via RESTful HTTP contracts.
- **Immutable Form Snapshots**: When an ERP purchase order is submitted for approval, it is locked (`PendingApproval`) and a JSON snapshot is transmitted to BPM, preventing mid-approval data tampering.
- **Direct SQL & Transaction Control**: Uses **Dapper** with raw T-SQL, `ROWVERSION` optimistic concurrency, filtered indexes, and `WITH (UPDLOCK, READPAST)` queue polling.

```mermaid
flowchart LR
    UI[Angular Console :4200]
    ERP[Erp.WebApi :5001]
    BPM[Bpm.WebApi :5002]
    ERPDB[(PocErpDb\nSQL Server 2022)]
    BPMDB[(PocBpmDb\nSQL Server 2022)]
    WORKER[OutboxDispatcherWorker\nBackgroundService]

    UI -->|REST API| ERP
    UI -->|REST API| BPM
    ERP -->|Dapper / RowVer| ERPDB
    ERP -->|POST /workflows/start\nJSON Snapshot| BPM
    BPM -->|Single Local Tx\nState + Outbox| BPMDB
    WORKER -->|UPDLOCK, READPAST| BPMDB
    WORKER -->|Idempotent Webhook\nEventId| ERP
```

---

## 2. Transactional Outbox & Idempotent Consumption Flow

To eliminate distributed dual-write inconsistencies without introducing heavy message brokers, BPM commits workflow state changes and outbox events inside a single local ACID transaction, while ERP guarantees idempotency via a composite primary key (`EventId, ConsumerName`).

```mermaid
sequenceDiagram
    participant Approver as Approver (Angular)
    participant BPM as Bpm.WebApi
    participant BpmDb as PocBpmDb
    participant Worker as OutboxDispatcherWorker
    participant ERP as Erp.WebApi
    participant ErpDb as PocErpDb

    Approver->>BPM: POST /api/workflows/{id}/approve (Final Step)
    BPM->>BpmDb: BEGIN TX: Update State=Approved + Insert OutboxMessage
    BpmDb-->>BPM: COMMIT
    BPM-->>Approver: 200 OK

    loop Every 2 Seconds
        Worker->>BpmDb: SELECT TOP(5) WITH (UPDLOCK, READPAST) WHERE ProcessedAt IS NULL
        Worker->>ERP: POST /api/webhooks/approval-result (EventId, BusinessKey)
        ERP->>ErpDb: BEGIN TX: INSERT SYS_ProcessedEvents + UPDATE PO Status
        alt First Delivery
            ErpDb-->>ERP: COMMIT
            ERP-->>Worker: 200 OK
            Worker->>BpmDb: UPDATE ProcessedAt = SYSUTCDATETIME()
        else Duplicate Delivery (SQL Error 2627/2601)
            ErpDb-->>ERP: PK Violation -> ROLLBACK
            ERP-->>Worker: 200 OK (Idempotent Ack)
        end
    end
```

---

## 3. Automated Integration Test & Concurrency Benchmark

All architectural invariants are verified via automated xUnit end-to-end integration tests (`tests/Poc.IntegrationTests`) against live Kestrel instances and SQL Server 2022:

| Test Suite | Scenario Verified | Measured Result |
| :--- | :--- | :--- |
| **`InventoryConcurrencyTests`** | **100 concurrent HTTP deductions** against initial stock of `10` (`SKU-SERVER-001`) using `ROWVERSION` + Jitter Retry | **208 ms** total · **10** `200 OK` · **90** `422 Insufficient` · **0** `5xx` · Final Stock = **`0`** (Zero Overselling) |
| **`BpmStateMachineTests`** | Illegal state transitions (recalling after Step 1 approval; approving an already approved workflow) | Rejected deterministically with `422 Unprocessable Entity` |
| **`EndToEndOutboxTests`** | Full PO lifecycle (`Draft` -> `PendingApproval` -> 2-step BPM approval -> Outbox Webhook sync) | ERP PO automatically transitioned to `Approved (2)` within 1 polling cycle |
| **`EndToEndOutboxTests`** | Duplicate Webhook delivery with identical `EventId` | Second delivery ignored idempotently; `SYS_ProcessedEvents` retained exact `1` row |

---

## 4. Repository Structure

```text
enterprise-erp-bpm-architecture-poc/
├── database/                         # Standalone T-SQL schemas, constraints & filtered indexes
│   ├── 01_init_erp_db.sql            # PocErpDb (ROWVERSION, CHECK >= 0, SYS_ProcessedEvents)
│   └── 02_init_bpm_db.sql            # PocBpmDb (FormSnapshotJson, IX_Outbox_Unprocessed)
├── backend/
│   ├── EnterprisePoc.sln
│   ├── Erp.WebApi/                   # Isolated ERP RESTful API (.NET 8 + Dapper)
│   └── Bpm.WebApi/                   # Isolated BPM Engine + State Machine + Outbox Worker
├── frontend/
│   └── poc-web-angular/              # Angular standalone interactive demo console
├── tests/
│   └── Poc.IntegrationTests/         # Automated xUnit E2E & concurrency benchmark suite
└── docker-compose.yml                # MS SQL Server 2022 container definition
```

---

## 5. Quick Start

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js LTS](https://nodejs.org/) & Angular CLI (`npm install -g @angular/cli`)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/)

### Run Locally
1. **Start MS SQL Server 2022 & Initialize Databases**:
   ```powershell
   docker compose up -d
   Get-Content database/01_init_erp_db.sql -Raw | docker exec -i poc-mssql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "YourStrong!Password123" -C -I
   Get-Content database/02_init_bpm_db.sql -Raw | docker exec -i poc-mssql /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "YourStrong!Password123" -C -I
   ```
2. **Execute Automated Integration Tests**:
   ```powershell
   dotnet test backend/EnterprisePoc.sln --logger "console;verbosity=detailed"
   ```
3. **Launch Services & Frontend Console** (in separate terminals):
   ```powershell
   dotnet run --project backend/Erp.WebApi
   dotnet run --project backend/Bpm.WebApi
   cd frontend/poc-web-angular && npm start
   ```
