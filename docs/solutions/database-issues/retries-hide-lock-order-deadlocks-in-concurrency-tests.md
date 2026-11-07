---
title: Concurrency tests that accept either outcome cannot catch a lock-order deadlock the retry hides
date: 2026-10-12
category: database-issues
module: memberships and ticket handlers
problem_type: database_issue
component: database
symptoms:
  - "Assigning a ticket to an administrator while that administrator removes the actor could deadlock (40P01)"
  - "The racing concurrency tests stayed green because the one-shot transient retry turned the deadlock into a normal 200 or 404"
root_cause: concurrency
resolution_type: code_fix
severity: high
retire_when: "Membership row locks are no longer taken by more than one code path, or the transient retry on 40P01 is removed; check backend/Application/Memberships/MembershipLocks.cs and TransientRetry."
tags: [postgresql, row-locks, for-share, for-update, deadlock, lock-order, concurrency-testing, retry, ef-core-interceptor]
---

# Concurrency tests that accept either outcome cannot catch a lock-order deadlock the retry hides

## Problem

KTD6 fixes one lock order between membership removal and ticket handlers. A removal locks the organization's administrator memberships `FOR UPDATE` in user-ID order, then the target membership. The first M3 ticket handlers locked the actor's membership `FOR SHARE`, then a new assignee's, one row at a time. When Ben assigns a ticket to Ada while Ada removes Ben, the removal holds Ada and waits for Ben, and the handler holds Ben and waits for Ada. That is a cycle, and PostgreSQL aborts one side with `40P01`.

The concurrency tests did not catch it. They raced the two requests and accepted either legitimate outcome, and the handler's one-shot transient retry (40P01/40001, KTD6) re-ran the aborted request, which then produced exactly one of those outcomes.

## Symptoms

- Under a real race, a removal against an assignment-to-an-administrator sometimes cost one deadlock abort plus a retry. No test failed and no 500 appeared.
- With the old per-row order restored as a mutation check, the deterministic administrator test and the 10-round race both failed. The race failed only because the statement counter showed the extra attempt (`docs/evidence/m3.md`, "Removal against ticket handlers").

## What Didn't Work

- **Racing requests and accepting "200 or 404".** Correct locking, and broken locking followed by a retry, look the same from outside.
- **Counting deadlocks with EF Core's `CommandFailed` interceptor.** The share lock is a `SELECT ... FOR SHARE`. PostgreSQL raises `40P01` while the rows are read, after the command itself started successfully, so command-failure interception never sees it (`tests/integration/Backend.IntegrationTests/Infrastructure/DatabaseCommandCounter.cs`).

## Solution

1. **Take every membership share lock in removal's order, in one statement** (`MembershipLocks.ShareMembershipsAsync`): `WHERE user_id = ANY(...) ORDER BY (role <> 'admin'), user_id FOR SHARE`. That is administrators first by user ID, then everyone else by user ID, which is the same order removal acquires. Never lock the actor and the assignee in two separate statements.
2. **Test lock order deterministically, not by racing** (`Memberships/TicketLockOrderTests`):
   - A `LockHolder` (its own connection and transaction) takes the exact row locks a removal would hold.
   - Fire the request and assert it is still blocked after a fixed delay.
   - Then make the holder take its next lock under `SET LOCAL lock_timeout`. If the request already holds that row, the holder fails with `55P03` instead of hanging.
   - Commit or roll back and assert the response.
3. **Count attempts, not failures.** `DatabaseCommandCounter` counts membership `FOR SHARE` statements in `ReaderExecutingAsync`. Each handler attempt sends exactly one, so `count == requests` proves no request was retried after a deadlock. Keep the racing test too, but assert the count.

## Why This Works

A deadlock needs two transactions to acquire overlapping rows in opposite orders. Sorting a single locking statement by the same key removal uses means a handler can only ever wait behind a removal, never hold a row the removal needs next. The deterministic test reproduces the dangerous interleaving every time instead of hoping the scheduler finds it. The statement count makes a hidden retry visible, so "the outcome was legitimate" stops being enough to pass.

## Prevention

- Any new code that locks memberships, such as the M4 notification worker's recipient recheck (KTD12), goes through `MembershipLocks`. One row is safe on its own; two or more rows in one transaction must use the shared order.
- For each new lock path, write a `LockHolder` test for the interleaving with removal. Any racing test must also assert the attempt count.
- Before trusting a concurrency test, run a mutation check: restore the wrong order and confirm the test fails.

## Related Issues

- Plan KTD6 and U5/U7 in `docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`.
- `docs/evidence/m3.md`: the deterministic and racing results, and the mutation check.
