-- Record counts compared by deploy/backup.sh and deploy/restore.sh, and recorded by performance/run.sh. One line.
SELECT 'tickets=' || (SELECT count(*) FROM tickets) || ' comments=' || (SELECT count(*) FROM comments)
    || ' activity_events=' || (SELECT count(*) FROM activity_events) || ' notifications=' || (SELECT count(*) FROM notifications)
    || ' users=' || (SELECT count(*) FROM users);
