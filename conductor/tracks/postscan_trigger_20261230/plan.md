# Track Plan

## Phase 1: Event-driven trigger for incremental library adds

- [x] Task: Write failing tests for `TrailerNewItemTrigger` (type filter via adapter, UpdateReason filter on ItemUpdated, debounce batching, dedup, queue cap, EnabledLibraries scope check, pipeline invocation per item) using `FakeLibraryManager` + fakes [checkpoint: eba0abd]
- [x] Task: Implement `TrailerNewItemTrigger` (subscribe ItemAdded/ItemUpdated, bounded dedup queue, debounce via version counter, EnabledLibraries scope check, `ProcessItemAsync(force: false)`) as `IHostedService` singleton [checkpoint: eba0abd]
- [x] Task: Register trigger in `PluginServiceRegistrator` (singleton + IHostedService factory so it is instantiated at startup) [checkpoint: eba0abd]
- [x] Task: Conductor - User Manual Verification 'Event-driven trigger for incremental library adds' (Protocol in workflow.md) - verified by user on real server 2027-01-01 [checkpoint: eba0abd]