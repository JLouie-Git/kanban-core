using KanbanCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KanbanCore.Tests.Common
{
    public sealed class ConcurrencyThrowingAppDbContext : AppDbContext
    {
        public ConcurrencyThrowingAppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            throw new DbUpdateConcurrencyException("Simulated concurrency failure.");
        }
    }

    public sealed class UniqueViolationThrowingAppDbContext : AppDbContext
    {
        private readonly string? _constraintName;

        public UniqueViolationThrowingAppDbContext(DbContextOptions<AppDbContext> options, string? contraintName) : base(options) 
        {
            _constraintName = contraintName;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var pg = CreateUniqueViolationPostgresException(_constraintName);

            throw new DbUpdateException("Simulated unique violation.", pg);
        }

        private static PostgresException CreateUniqueViolationPostgresException(string? constraintName)
        {
            return new PostgresException(
                messageText: "duplicate key value violates unique constraint",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.UniqueViolation,
                detail: null,
                hint: null,
                position: 0,
                where: null,
                schemaName: null,
                tableName: null,
                columnName: null,
                dataTypeName: null,
                constraintName: constraintName,
                file: null,
                line: null,
                routine: null
            );
        }
    }

    public sealed class SaveCountingAppDbContext : AppDbContext
    {
        public int SaveChangesAsyncCallCount { get; private set; }

        public SaveCountingAppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesAsyncCallCount++;
            return await base.SaveChangesAsync(cancellationToken);
        }
    }

    public sealed class SerializationFailureThrowingAppDbContext : AppDbContext
    {
        public SerializationFailureThrowingAppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var pg = new PostgresException(
                messageText: "could not serialize access due to read/write dependencies among transactions",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.SerializationFailure,
                detail: null,
                hint: null,
                position: 0,
                where: null,
                schemaName: null,
                tableName: null,
                columnName: null,
                dataTypeName: null,
                constraintName: null,
                file: null,
                line: null,
                routine: null
            );

            throw new DbUpdateException("Simulated serialization failure.", pg);
        }
    }

    public sealed class ConcurrencyThrowingKanbanDbContext : KanbanDbContext
    {
        public ConcurrencyThrowingKanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            throw new DbUpdateConcurrencyException("Simulated concurrency failure.");
        }
    }

    public sealed class SaveCountingKanbanDbContext : KanbanDbContext
    {
        public int SaveChangesAsyncCallCount { get; private set; }

        public SaveCountingKanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesAsyncCallCount++;
            return await base.SaveChangesAsync(cancellationToken);
        }
    }

    public sealed class SerializationFailureThrowingKanbanDbContext : KanbanDbContext
    {
        public SerializationFailureThrowingKanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options) { }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var pg = new PostgresException(
                messageText: "could not serialize access due to read/write dependencies among transactions",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.SerializationFailure,
                detail: null,
                hint: null,
                position: 0,
                where: null,
                schemaName: null,
                tableName: null,
                columnName: null,
                dataTypeName: null,
                constraintName: null,
                file: null,
                line: null,
                routine: null
            );

            throw new DbUpdateException("Simulated serialization failure.", pg);
        }
    }

    public sealed class UniqueViolationThrowingKanbanDbContext : KanbanDbContext
    {
        private readonly string? _constraintName;

        public UniqueViolationThrowingKanbanDbContext(
            DbContextOptions<KanbanDbContext> options,
            string? constraintName = null) : base(options)
        {
            _constraintName = constraintName;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var pg = CreateUniqueViolationPostgresException(_constraintName);

            throw new DbUpdateException("Simulated unique violation.", pg);
        }

        private static PostgresException CreateUniqueViolationPostgresException(string? constraintName)
        {
            return new PostgresException(
                messageText: "duplicate key value violates unique constraint",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.UniqueViolation,
                detail: null,
                hint: null,
                position: 0,
                where: null,
                schemaName: null,
                tableName: null,
                columnName: null,
                dataTypeName: null,
                constraintName: constraintName,
                file: null,
                line: null,
                routine: null
            );
        }
    }

    public sealed class ForeignKeyViolationThrowingKanbanDbContext : KanbanDbContext
    {
        public ForeignKeyViolationThrowingKanbanDbContext(DbContextOptions<KanbanDbContext> options) : base(options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var pg = new PostgresException(
                messageText: "insert or update on table violates foreign key constraint",
                severity: "ERROR",
                invariantSeverity: "ERROR",
                sqlState: PostgresErrorCodes.ForeignKeyViolation,
                detail: null,
                hint: null,
                position: 0,
                where: null,
                schemaName: null,
                tableName: null,
                columnName: null,
                dataTypeName: null,
                constraintName: "FK_Statuses_Boards_BoardId",
                file: null,
                line: null,
                routine: null
            );

            throw new DbUpdateException("Simulated foreign key violation.", pg);
        }
    }
}
