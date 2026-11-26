using Xunit;

// Myria.Lib.Core is built around static, process-wide state (GameService, ItemFactory,
// QuestManager), and Myria.Mono adds its own on top (SettingsService.Current). Running test
// classes in parallel would let them interfere nondeterministically, so parallelization is
// disabled assembly-wide — the same decision every other suite in the solution already made
// for the same reason.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
