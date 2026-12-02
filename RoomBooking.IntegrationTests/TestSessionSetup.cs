using Bogus;

namespace RoomBooking.IntegrationTests;

public static class TestSessionSetup
{
    private const string SeedVariable = "ROOMBOOKING_TEST_SEED";
    private const int DefaultSeed = 20261202;

    /// <summary>
    /// Fixes the seed of every Bogus faker, so a failed run can be repeated with the same generated data.
    /// Set ROOMBOOKING_TEST_SEED to try another seed.
    /// </summary>
    [Before(HookType.TestSession)]
    public static void SeedFakers()
    {
        int seed = int.TryParse(Environment.GetEnvironmentVariable(SeedVariable), out int value) ? value : DefaultSeed;
        Randomizer.Seed = new Random(seed);
        Console.WriteLine($"Bogus seed: {seed} (set {SeedVariable} to change it)");
    }
}
