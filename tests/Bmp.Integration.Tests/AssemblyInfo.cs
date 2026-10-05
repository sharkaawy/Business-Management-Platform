// Every test class creates its own SQL Server database from the full model and seed. Creating dozens at once makes
// SQL Server exceed the 30 s command timeout on a developer machine, so the classes run a few at a time.
[assembly: CollectionBehavior(MaxParallelThreads = 4)]
