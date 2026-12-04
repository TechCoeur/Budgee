-- Reapply after the BG29 migration if the role was created later.
GRANT USAGE ON SCHEMA budgee TO budgee_deletion_worker;
GRANT EXECUTE ON FUNCTION budgee.claim_account_deletion(),
    budgee.mark_provider_deleted(uuid), budgee.finish_account_deletion(uuid)
    TO budgee_deletion_worker;
