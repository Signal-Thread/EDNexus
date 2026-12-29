using System.Globalization;
using Microsoft.Data.Sqlite;

namespace EDNexus.Ebs.Services;

/// <summary><see cref="IViewerSyncStore"/> backed by <see cref="EbsDatabase"/>, so what viewers are still owed survives a restart.</summary>
public sealed class SqliteViewerSyncStore(EbsDatabase database, TimeProvider timeProvider) : IViewerSyncStore
{
    /// <inheritdoc />
    public ViewerTelling Begin(string channelId) => Begin(channelId, retry: false)!;

    /// <inheritdoc />
    public ViewerTelling? BeginRetry(string channelId) => Begin(channelId, retry: true);

    private ViewerTelling? Begin(string channelId, bool retry)
    {
        var now = timeProvider.GetUtcNow();
        using var connection = database.Open();
        // The write lock up front: a deferred transaction that reads first can fail to upgrade when another writer got in.
        using var transaction = connection.BeginTransaction(deferred: false);

        var telling = new ViewerTelling(channelId, Guid.NewGuid().ToString("N"), now, 0);
        if (retry)
        {
            using var leftover = Command(connection, transaction,
                "SELECT MAX(since), MIN(attempts) FROM viewer_sync WHERE channel_id = $channel AND in_flight_until <= $now;",
                ("$channel", channelId), ("$now", Timestamp(now)));
            using var reader = leftover.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(0)) return null;
            telling = telling with
            {
                Since = DateTimeOffset.Parse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Attempts = reader.GetInt32(1) + 1,
            };
        }

        using var begin = Command(connection, transaction,
            """
            DELETE FROM viewer_sync WHERE channel_id = $channel AND in_flight_until <= $now;
            INSERT INTO viewer_sync (channel_id, op_id, since, attempts, in_flight_until, due_at)
            VALUES ($channel, $op, $since, $attempts, $until, $until);
            """,
            ("$channel", channelId), ("$now", Timestamp(now)), ("$op", telling.OperationId), ("$since", Timestamp(telling.Since)),
            ("$attempts", telling.Attempts), ("$until", Timestamp(now + IViewerSyncStore.InFlight)));
        begin.ExecuteNonQuery();
        transaction.Commit();
        return telling;
    }

    /// <inheritdoc />
    public void End(ViewerTelling telling)
    {
        using var connection = database.Open();
        using var command = Command(connection, null, "DELETE FROM viewer_sync WHERE channel_id = $channel AND op_id = $op;",
            ("$channel", telling.ChannelId), ("$op", telling.OperationId));
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void Leave(ViewerTelling telling, DateTimeOffset inFlightUntil, DateTimeOffset dueAt)
    {
        using var connection = database.Open();
        using var command = Command(connection, null,
            "UPDATE viewer_sync SET in_flight_until = $until, due_at = $due WHERE channel_id = $channel AND op_id = $op;",
            ("$until", Timestamp(inFlightUntil)), ("$due", Timestamp(dueAt)), ("$channel", telling.ChannelId), ("$op", telling.OperationId));
        command.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetDue(int limit)
    {
        using var connection = database.Open();
        using var command = Command(connection, null,
            "SELECT channel_id FROM viewer_sync WHERE due_at <= $now GROUP BY channel_id ORDER BY MIN(due_at) LIMIT $limit;",
            ("$now", Timestamp(timeProvider.GetUtcNow())), ("$limit", limit));
        using var reader = command.ExecuteReader();
        var channels = new List<string>();
        while (reader.Read()) channels.Add(reader.GetString(0));
        return channels;
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    // Fixed-width round-trip UTC text, so it compares correctly as text.
    private static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
