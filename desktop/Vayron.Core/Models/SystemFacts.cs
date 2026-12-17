namespace Vayron.Core.Models;

public sealed record SystemFacts(string OperatingSystem, string Processor, string ProcessorVendor, string CoreCount, string BoardManufacturer, string BoardModel, string BiosManufacturer, string BiosVersion, string BiosDate, string ReadAt);
public sealed record MemoryDiagnosticEvent(DateTimeOffset? At, string Provider, string Summary)
{
    public string AtDisplay => At?.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")) ?? "Date indisponible";
}
public sealed record BiosGuideItem(string Id, string Title, string Compatibility, string Benefit, string Risks, bool Completed);
