-- Reapply after the BG29 migration if the role was created later.
GRANT USAGE ON SCHEMA budgee TO budgee_deletion_worker;
GRANT EXECUTE ON FUNCTION budgee.claim_account_deletion(),
    budgee.mark_provider_deleted(uuid), budgee.finish_account_deletion(uuid)
    TO budgee_deletion_worker;
-- BG-33: the same unprivileged background worker role drives the scheduled job queue.
GRANT EXECUTE ON FUNCTION budgee.enqueue_due_jobs(), budgee.claim_scheduled_job(integer),
    budgee.complete_scheduled_job(uuid, uuid), budgee.discard_scheduled_job(uuid, uuid, text),
    budgee.fail_scheduled_job(uuid, uuid, text), budgee.scheduled_job_failures()
    TO budgee_deletion_worker;
