-- Operations after which viewers already watching may be shown something other than what channel_state holds.
-- A row is written in the same transaction as the change, before Twitch is told, and removed once a send of what is
-- stored has been confirmed. Whatever is left is re-sent by the cron. No token is involved: the usual reason for a
-- leftover row is that the sign-in behind it has ended. See src/db/viewers.ts.
-- WITHOUT ROWID and no second index: every publish writes and deletes a row, and the table is empty when all is well.
CREATE TABLE viewer_sync (
    channel_id      TEXT NOT NULL,
    op_id           TEXT NOT NULL,
    since           TEXT NOT NULL,    -- when the change was made; the cron gives up a day after it
    attempts        INTEGER NOT NULL, -- cron attempts so far
    in_flight_until TEXT NOT NULL,    -- until then a message of this operation may still reach viewers
    due_at          TEXT NOT NULL,    -- when the cron may take it over
    PRIMARY KEY (channel_id, op_id)
) WITHOUT ROWID;
