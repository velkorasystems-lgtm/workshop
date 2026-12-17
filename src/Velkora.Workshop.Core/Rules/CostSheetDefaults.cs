using Velkora.Workshop.Core.Domain;

namespace Velkora.Workshop.Core.Rules;

/// <summary>
/// The rows of the garage's paper costing sheet, in the order they are printed.
/// Loaded once into a new garage; after that the list is edited in Settings.
/// </summary>
public static class CostSheetDefaults
{
    public static CostSheetRow[] Rows()
    {
        var rows = new List<CostSheetRow>();
        void Add(CostSheetPart part, string label, string detail = "", CostRowKind kind = CostRowKind.Stock) =>
            rows.Add(new CostSheetRow { Id = rows.Count + 1, Part = part, Label = label, Detail = detail, Kind = kind, SortOrder = (rows.Count(r => r.Part == part) + 1) * 10, IsActive = true });

        const CostSheetPart P = CostSheetPart.Paint, D = CostSheetPart.Denting, I = CostSheetPart.InsuranceConsumables;
        Add(P, "Cataloy (local)");
        Add(P, "Cataloy (import)");
        foreach (var grit in new[] { "60", "80", "120", "180", "320", "400", "600", "800", "1200", "1500", "3M 2000", "3M 2500" }) Add(P, "Sanding papers", grit);
        foreach (var size in new[] { "40 / 60", "80 / 120", "180 / 320" }) Add(P, "Sanding disc", size);
        foreach (var name in new[] { "2K filler", "2K thinner", "Washing thinner", "Masking tape", "Papers", "Filter", "Tack cloth", "Plastic primer" }) Add(P, name);
        foreach (var name in new[] { "Paint, under code (filler)", "Paint, main", "Paint, pearl", "Paint, under body coating" }) Add(P, name, kind: CostRowKind.Paint);
        foreach (var name in new[] { "Lacquer (Nippon)", "Lacquer (Rapid)", "Cotton waste" }) Add(P, name);

        foreach (var name in new[] { "Cutting disc", "Grinding disc", "Flap disc", "Grill bid", "Plastic welding staples", "Number plate holders", "Cable tie" }) Add(D, name);

        foreach (var name in new[] { "Nut and bolt", "Clips", "Double tape", "Body sealant", "Windscreen sealant", "Bulbs", "Brake oil", "Coolant", "Engine oil", "Gear box oil" }) Add(I, name);
        Add(I, "Wheel alignment", kind: CostRowKind.Charge);
        Add(I, "AC re-gas", kind: CostRowKind.Charge);
        return [.. rows];
    }
}
