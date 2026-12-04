// One throwaway database for the whole run; the test classes share it, so they run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
