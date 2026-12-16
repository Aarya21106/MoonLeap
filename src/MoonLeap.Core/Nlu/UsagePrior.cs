namespace MoonLeap.Core.Nlu;

/// <summary>How likely an app is to be the one meant, from how recently and how often the user has used it with MoonLeap.</summary>
public static class UsagePrior
{
    public static double Compute(int useCount, TimeSpan? sinceLastUse)
    {
        double recency = sinceLastUse switch
        {
            null => 0,
            { } t when t < TimeSpan.FromMinutes(10) => 0.12,
            { } t when t < TimeSpan.FromHours(1) => 0.08,
            { } t when t < TimeSpan.FromHours(24) => 0.04,
            _ => 0,
        };
        double frequency = Math.Min(0.06, 0.02 * Math.Log2(useCount + 1));
        return recency + frequency;
    }
}
