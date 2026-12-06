using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Invensys.Bmw.Infrastructure.Migrations;

[DbContext(typeof(HistoryDatabase))]
[Migration("20261206000200_RetainClearEvidence")]
public sealed class RetainClearEvidence : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.Sql("""
            CREATE TABLE ClearEvidence (
                AuditId TEXT NOT NULL REFERENCES History(Id),
                SnapshotId TEXT NOT NULL REFERENCES History(Id),
                PRIMARY KEY (AuditId, SnapshotId)
            );
            CREATE INDEX IX_ClearEvidence_SnapshotId ON ClearEvidence(SnapshotId);
            INSERT INTO ClearEvidence (AuditId, SnapshotId)
            SELECT DISTINCT audit.Id, snapshot.Id
            FROM History audit, json_each(json_array(
                json_extract(audit.Json, '$.data.beforeScanId'), json_extract(audit.Json, '$.data.afterScanId')
            )) evidence
            JOIN History snapshot ON snapshot.Id = upper(evidence.value)
            WHERE audit.Kind = 'clear';

            CREATE TRIGGER ClearEvidence_Insert AFTER INSERT ON History WHEN NEW.Kind = 'clear'
            BEGIN
                INSERT INTO ClearEvidence (AuditId, SnapshotId)
                SELECT DISTINCT NEW.Id, upper(value)
                FROM json_each(json_array(json_extract(NEW.Json, '$.data.beforeScanId'),
                    json_extract(NEW.Json, '$.data.recheckScanId'), json_extract(NEW.Json, '$.data.afterScanId')))
                WHERE value IS NOT NULL;
            END;

            CREATE TRIGGER ClearEvidence_Verification AFTER UPDATE OF Json ON History
            WHEN NEW.Kind = 'clear' AND json_extract(NEW.Json, '$.data.afterScanId') IS NOT NULL
                AND json_extract(NEW.Json, '$.data.afterScanId') IS NOT json_extract(OLD.Json, '$.data.afterScanId')
            BEGIN
                INSERT INTO ClearEvidence (AuditId, SnapshotId)
                VALUES (NEW.Id, upper(json_extract(NEW.Json, '$.data.afterScanId')));
            END;

            CREATE TRIGGER ClearEvidence_Retain BEFORE DELETE ON History
            WHEN OLD.Kind = 'clear' OR EXISTS (SELECT 1 FROM ClearEvidence WHERE SnapshotId = OLD.Id)
            BEGIN
                SELECT RAISE(ABORT, 'Fault-clear evidence is retained');
            END;
            """);
    }

    protected override void Down(MigrationBuilder migration) => migration.Sql("""
        DROP TRIGGER ClearEvidence_Retain;
        DROP TRIGGER ClearEvidence_Verification;
        DROP TRIGGER ClearEvidence_Insert;
        DROP TABLE ClearEvidence;
        """);

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => HistoryDatabase.Configure(modelBuilder);
}
