using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Schema;

/// <summary>
/// The database itself rejects cross-organization relationships and duplicates (R8, KTD7), even when the
/// insert comes straight from the app role with no application check in the way.
/// </summary>
public sealed class ConstraintTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private const string ForeignKeyViolation = "23503";
    private const string UniqueViolation = "23505";
    private const string CheckViolation = "23514";
    private const string InsufficientPrivilege = "42501";

    private readonly Guid _acmeTicket = Guid.CreateVersion7();
    private readonly Guid _acmeEvent = Guid.CreateVersion7();

    public async ValueTask InitializeAsync()
    {
        await database.EnsureSeededAsync();
        await database.ExecuteAsync($"""
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            VALUES ('{_acmeTicket}', '{Acme}', 'Printer jammed', '', 'open', '{Ben}', '{Ada}', 1, now(), now());
            INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
            VALUES ('{_acmeEvent}', '{Acme}', '{_acmeTicket}', '{Ada}', 'created', jsonb_build_object(), now());
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Ticket_assignee_must_be_a_member_of_the_tickets_organization()
    {
        // Covers AE6 at the database layer: Gus belongs only to Globex.
        await AssertRejected(ForeignKeyViolation, $"""
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', 'Cross-org', '', 'open', '{Gus}', '{Ada}', 1, now(), now())
            """);
    }

    [Fact]
    public async Task Reassigning_a_ticket_to_a_non_member_is_rejected()
    {
        await AssertRejected(ForeignKeyViolation, $"UPDATE tickets SET assignee_id = '{Hana}' WHERE id = '{_acmeTicket}'");
    }

    [Fact]
    public async Task Comment_cannot_reference_a_ticket_in_another_organization()
    {
        await AssertRejected(ForeignKeyViolation, $"""
            INSERT INTO comments (id, org_id, ticket_id, author_id, body, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Globex}', '{_acmeTicket}', '{Gus}', 'hi', now())
            """);
    }

    [Fact]
    public async Task Activity_event_cannot_reference_a_ticket_in_another_organization()
    {
        await AssertRejected(ForeignKeyViolation, $"""
            INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Globex}', '{_acmeTicket}', '{Gus}', 'created', jsonb_build_object(), now())
            """);
    }

    [Fact]
    public async Task Notification_cannot_reference_an_event_in_another_organization()
    {
        await AssertRejected(ForeignKeyViolation, $"""
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Globex}', '{Gus}', '{_acmeEvent}', '{_acmeTicket}', now())
            """);
    }

    [Fact]
    public async Task Duplicate_membership_is_rejected()
    {
        await AssertRejected(UniqueViolation,
            $"INSERT INTO memberships (org_id, user_id, role, created_at) VALUES ('{Acme}', '{Ben}', 'member', now())");
    }

    [Fact]
    public async Task Second_notification_for_the_same_event_and_recipient_is_rejected()
    {
        string Insert() => $"""
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{Ben}', '{_acmeEvent}', '{_acmeTicket}', now())
            """;
        await database.ExecuteAsync(Insert());

        await AssertRejected(UniqueViolation, Insert());
    }

    [Fact]
    public async Task Second_notification_work_row_for_the_same_event_and_recipient_is_rejected()
    {
        string Insert() => $"""
            INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{_acmeEvent}', '{Ben}', 'pending', 0, now(), now(), now())
            """;
        await database.ExecuteAsync(Insert());

        await AssertRejected(UniqueViolation, Insert());
    }

    [Fact]
    public async Task Second_idempotency_record_with_the_same_scope_and_key_is_rejected()
    {
        string Insert() => $"""
            INSERT INTO idempotency_records (id, org_id, actor_id, operation, key, request_hash, status_code, resource_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{Ada}', 'create_ticket', 'key-12345678', '\x00', 201, '{_acmeTicket}', now())
            """;
        await database.ExecuteAsync(Insert());

        await AssertRejected(UniqueViolation, Insert());
    }

    [Fact]
    public async Task Notification_work_cannot_reference_an_event_in_another_organization()
    {
        await AssertRejected(ForeignKeyViolation, $"""
            INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Globex}', '{_acmeEvent}', '{Gus}', 'pending', 0, now(), now(), now())
            """);
    }

    [Fact]
    public async Task Membership_role_outside_admin_and_member_is_rejected()
    {
        await AssertRejected(CheckViolation, $"UPDATE memberships SET role = 'owner' WHERE org_id = '{Acme}' AND user_id = '{Ben}'");
    }

    [Fact]
    public async Task Notification_work_state_outside_the_lifecycle_is_rejected()
    {
        await AssertRejected(CheckViolation, $"""
            INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{_acmeEvent}', '{Ben}', 'bogus', 0, now(), now(), now())
            """);
    }

    [Fact]
    public async Task The_app_role_cannot_rewrite_the_migrations_history()
    {
        await AssertRejected(InsufficientPrivilege,
            """INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('99999999999999_Fake', '10.0.12')""");
        await AssertRejected(InsufficientPrivilege, """DELETE FROM "__EFMigrationsHistory" """);
    }

    [Fact]
    public async Task A_stale_ticket_version_fails_the_save_with_a_concurrency_exception()
    {
        await using var first = database.CreateAppContext();
        await using var second = database.CreateAppContext();
        var mine = await first.Tickets.SingleAsync(t => t.Id == _acmeTicket, TestContext.Current.CancellationToken);
        var theirs = await second.Tickets.SingleAsync(t => t.Id == _acmeTicket, TestContext.Current.CancellationToken);

        mine.Title = "First editor";
        mine.Version++;
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        theirs.Title = "Second editor";
        theirs.Version++;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal("First editor", await database.ScalarAsync<string>($"SELECT title FROM tickets WHERE id = '{_acmeTicket}'"));
    }

    [Fact]
    public async Task Ticket_status_outside_the_workflow_is_rejected()
    {
        await AssertRejected(CheckViolation, $"UPDATE tickets SET status = 'reopened' WHERE id = '{_acmeTicket}'");
    }

    private async Task AssertRejected(string sqlState, string sql)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(() => database.ExecuteAsync(sql));
        Assert.Equal(sqlState, exception.SqlState);
    }
}
