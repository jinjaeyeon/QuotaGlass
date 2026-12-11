namespace QuotaGlass.Models;

public sealed record SystemResourceHistory(
    IReadOnlyList<double> Cpu,
    IReadOnlyList<double> Memory);
