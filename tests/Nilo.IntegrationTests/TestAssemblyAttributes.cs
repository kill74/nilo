using Xunit;

// Fixtures share process-wide environment configuration and each boots its
// own SQL Server container, so classes run one at a time for determinism.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
