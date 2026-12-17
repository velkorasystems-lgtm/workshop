using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record MachineInput(string? Name, decimal ChargePerGram, bool IsActive);

public sealed record BaseInput(long MachineId, string? Code, string? Name, decimal PricePerKg, string? Swatch, decimal RefillLevelKg);

public sealed record BasePrice(long BaseId, decimal PricePerKg);

public sealed record BaseRow(long Id, long MachineId, string Code, string Name, string Swatch, decimal PricePerKg, DateOnly PriceFrom,
    long StockItemId, decimal StockKg, decimal RefillLevelKg, decimal UsedLast30Kg, int? DaysLeft);

public sealed record MachineRow(long Id, string Name, decimal ChargePerGram, bool IsActive, int Bases, int Formulas);

public sealed record FormulaHit(long Id, long MachineId, string ColourCode, string Name, string Variant, int Bases, int UsedThisMonth);

public sealed record MixLine(long BaseId, string Code, string Name, string Swatch, decimal Percent, decimal Grams, decimal PricePerKg, decimal Cost);

public sealed record MixPreview(long FormulaId, string ColourCode, string Name, string Variant, decimal Grams, IReadOnlyList<MixLine> Lines,
    decimal BaseCost, decimal ChargePerGram, decimal MachineCharge, decimal Total, DateOnly PricesFrom);

public sealed record MixInput(long JobId, long FormulaId, decimal Grams, bool AtHandover);

public sealed record ImportResult(int Formulas, int Lines, IReadOnlyList<string> Errors);

public sealed class PaintService(WorkshopDb db, IClock clock)
{
    public async Task<IReadOnlyList<MachineRow>> MachinesAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var machines = await db.PaintMachines.AsNoTracking().OrderBy(m => m.Name).ToListAsync(ct);
        var bases = await db.PaintBases.AsNoTracking().GroupBy(b => b.MachineId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var formulas = await db.PaintFormulas.AsNoTracking().GroupBy(b => b.MachineId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return machines.Select(m => new MachineRow(m.Id, m.Name, m.ChargePerGram, m.IsActive, bases.GetValueOrDefault(m.Id), formulas.GetValueOrDefault(m.Id))).ToList();
    }

    public async Task<PaintMachine> SaveMachineAsync(Actor actor, long? id, MachineInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PaintEdit);
        if (r.ChargePerGram is < 0 or > 1000) throw new BusinessRuleException("chargePerGram", "Charge per gram must be zero or more.");
        var m = id is { } x ? await db.PaintMachines.FirstOrDefaultAsync(v => v.Id == x, ct) ?? throw new NotFoundException("Machine not found.") : new PaintMachine();
        var before = id is null ? null : new { m.Name, m.ChargePerGram, m.IsActive };
        m.Name = Text.Required(r.Name, "name", "Machine name", 60);
        m.ChargePerGram = Math.Round(r.ChargePerGram, 4);
        m.IsActive = r.IsActive;
        if (await db.PaintMachines.AnyAsync(v => v.Name == m.Name && v.Id != m.Id, ct)) throw new BusinessRuleException("name", "A machine with this name already exists.");
        if (id is null) db.PaintMachines.Add(m);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, id is null ? "create" : "update", "paint_machine", m.Id, before, new { m.Name, m.ChargePerGram, m.IsActive });
        await db.SaveChangesAsync(ct);
        return m;
    }

    /// <summary>Adds a base paint, with its own stock item counted in kg so receiving and use go through the stores.</summary>
    public async Task<PaintBase> AddBaseAsync(Actor actor, BaseInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PaintEdit);
        var machine = await db.PaintMachines.FirstOrDefaultAsync(m => m.Id == r.MachineId, ct) ?? throw new BusinessRuleException("machineId", "Choose the machine.");
        var code = Text.Required(r.Code, "code", "Base code", 20).ToUpperInvariant();
        var name = Text.Required(r.Name, "name", "Base name", 80);
        if (r.PricePerKg < 0) throw new BusinessRuleException("pricePerKg", "Price can't be negative.");
        if (await db.PaintBases.AnyAsync(b => b.MachineId == machine.Id && b.Code == code, ct)) throw new BusinessRuleException("code", $"{code} is already on {machine.Name}.");
        var swatch = Text.Optional(r.Swatch, "swatch", "Colour", 9);
        if (swatch.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(swatch, "^#[0-9a-fA-F]{6}$")) throw new BusinessRuleException("swatch", "Colour must look like #A1B2C3.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = new StockItem { Name = $"{code} {name}, {machine.Name}", Category = StockCategory.Paint, Unit = "kg", ReorderLevel = Math.Max(0, Money.RoundQty(r.RefillLevelKg)), CreatedAt = clock.Now };
        db.StockItems.Add(item);
        await db.SaveChangesAsync(ct);
        var b = new PaintBase { MachineId = machine.Id, Code = code, Name = name, PricePerKg = Money.Round(r.PricePerKg), PriceFrom = LocalTime.Today(clock), Swatch = swatch, StockItemId = item.Id };
        db.PaintBases.Add(b);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create", "paint_base", b.Id, after: new { machine = machine.Name, code, name, r.PricePerKg });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return b;
    }

    /// <summary>New market prices. Mixes already recorded keep the price they were made at.</summary>
    public async Task UpdatePricesAsync(Actor actor, IReadOnlyList<BasePrice> prices, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PaintEdit);
        if (prices.Any(p => p.PricePerKg < 0)) throw new BusinessRuleException("pricePerKg", "Prices can't be negative.");
        var ids = prices.Select(p => p.BaseId).ToList();
        var bases = await db.PaintBases.Where(b => ids.Contains(b.Id)).ToListAsync(ct);
        var changed = new List<object>();
        foreach (var p in prices)
        {
            var b = bases.FirstOrDefault(x => x.Id == p.BaseId) ?? throw new BusinessRuleException("baseId", "A base paint was not found. Reload the page.");
            var price = Money.Round(p.PricePerKg);
            if (price == b.PricePerKg) continue;
            changed.Add(new { b.Code, from = b.PricePerKg, to = price });
            b.PricePerKg = price;
            b.PriceFrom = LocalTime.Today(clock);
        }
        if (changed.Count == 0) return;
        Audit.Add(db, clock, actor, "update_prices", "paint_base", "many", after: changed);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<BaseRow>> BasesAsync(Actor actor, long machineId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var bases = await db.PaintBases.AsNoTracking().Include(b => b.StockItem).Where(b => b.MachineId == machineId).OrderBy(b => b.Code).ToListAsync(ct);
        var since = clock.Now.AddDays(-30);
        var itemIds = bases.Select(b => b.StockItemId).ToList();
        var used = await db.StockMovements.AsNoTracking().Where(m => itemIds.Contains(m.ItemId) && m.At >= since && m.Type == MovementType.PaintMix)
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Kg = -g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Kg, ct);
        return bases.Select(b =>
        {
            var kg = b.StockItem!.QtyOnHand;
            var u = used.GetValueOrDefault(b.StockItemId);
            int? days = u > 0 ? (int)Math.Floor(kg / (u / 30m)) : null;
            return new BaseRow(b.Id, b.MachineId, b.Code, b.Name, b.Swatch, b.PricePerKg, b.PriceFrom, b.StockItemId, kg, b.StockItem.ReorderLevel, u, days);
        }).OrderBy(b => b.DaysLeft ?? int.MaxValue).ThenBy(b => b.Code).ToList();
    }

    public static string ColourKey(string code) => new(code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    public async Task<IReadOnlyList<FormulaHit>> FindAsync(Actor actor, long machineId, string? q, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var term = Text.Clean(q);
        var key = ColourKey(term);
        var query = db.PaintFormulas.AsNoTracking().Where(f => f.MachineId == machineId);
        if (term.Length > 0)
            query = query.Where(f => (key.Length > 0 && f.ColourKey.Contains(key)) || EF.Functions.ILike(f.Name, $"%{term.Replace("%", "").Replace("_", "")}%"));
        var list = await query.OrderBy(f => f.ColourKey).ThenBy(f => f.Variant).Take(20).Select(f => new { f.Id, f.MachineId, f.ColourCode, f.Name, f.Variant, Bases = f.Lines.Count }).ToListAsync(ct);
        var monthStart = new DateTimeOffset(new DateOnly(LocalTime.Today(clock).Year, LocalTime.Today(clock).Month, 1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var ids = list.Select(l => l.Id).ToList();
        var uses = await db.PaintMixes.AsNoTracking().Where(m => ids.Contains(m.FormulaId) && m.At >= monthStart)
            .GroupBy(m => m.FormulaId).Select(g => new { g.Key, Jobs = g.Select(m => m.JobId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.Jobs, ct);
        return list.Select(f => new FormulaHit(f.Id, f.MachineId, f.ColourCode, f.Name, f.Variant, f.Bases, uses.GetValueOrDefault(f.Id))).ToList();
    }

    /// <summary>Splits the grams over the formula's bases. The last rounding difference goes to the biggest base, so the grams add up exactly.</summary>
    public static IReadOnlyList<(PaintBase Base, decimal Percent, decimal Grams, decimal Cost)> Split(PaintFormula f, IReadOnlyDictionary<long, PaintBase> bases, decimal grams)
    {
        var total = f.Lines.Sum(l => l.GramsPer1000);
        if (total <= 0) throw new BusinessRuleException("formula", "This formula has no amounts.");
        var parts = f.Lines.OrderByDescending(l => l.GramsPer1000).Select(l => (Line: l, Grams: Math.Round(grams * l.GramsPer1000 / total, 1, MidpointRounding.AwayFromZero))).ToList();
        var diff = grams - parts.Sum(p => p.Grams);
        parts[0] = (parts[0].Line, parts[0].Grams + diff);
        return parts.Select(p =>
        {
            var b = bases[p.Line.BaseId];
            return (b, Math.Round(100m * p.Line.GramsPer1000 / total, 1, MidpointRounding.AwayFromZero), p.Grams, Money.Round(p.Grams / 1000m * b.PricePerKg));
        }).ToList();
    }

    public async Task<MixPreview> PreviewAsync(Actor actor, long formulaId, decimal grams, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        if (grams is <= 0 or > 100_000) throw new BusinessRuleException("grams", "Enter the grams needed.");
        var (f, machine, bases) = await LoadFormulaAsync(formulaId, ct);
        var split = Split(f, bases, Money.Round(grams));
        var baseCost = split.Sum(s => s.Cost);
        var charge = Money.Round(grams * machine.ChargePerGram);
        return new MixPreview(f.Id, f.ColourCode, f.Name, f.Variant, Money.Round(grams),
            split.Select(s => new MixLine(s.Base.Id, s.Base.Code, s.Base.Name, s.Base.Swatch, s.Percent, s.Grams, s.Base.PricePerKg, s.Cost)).ToList(),
            baseCost, machine.ChargePerGram, charge, baseCost + charge, bases.Values.Select(b => b.PriceFrom).DefaultIfEmpty(LocalTime.Today(clock)).Max());
    }

    private async Task<(PaintFormula, PaintMachine, Dictionary<long, PaintBase>)> LoadFormulaAsync(long formulaId, CancellationToken ct)
    {
        var f = await db.PaintFormulas.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == formulaId, ct) ?? throw new NotFoundException("Formula not found.");
        var machine = await db.PaintMachines.AsNoTracking().FirstAsync(m => m.Id == f.MachineId, ct);
        var ids = f.Lines.Select(l => l.BaseId).ToList();
        var bases = await db.PaintBases.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        return (f, machine, bases);
    }

    /// <summary>Records a mix on a job: the cost at today's base prices, the machine charge, and the base paint taken out of stock.</summary>
    public async Task<long> RecordMixAsync(Actor actor, MixInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == r.JobId, ct) ?? throw new NotFoundException("Job not found.");
        if (job.Status is JobStatus.Closed or JobStatus.Cancelled) throw new BusinessRuleException("jobId", "This job is closed.");
        if (await db.CostingSheets.AnyAsync(c => c.JobId == job.Id && c.AllocatedAt != null, ct)) throw new BusinessRuleException("jobId", "This job's costing sheet is already locked.");
        if (await db.RepaintSheets.AnyAsync(c => c.JobId == job.Id && c.DecidedAt != null, ct)) throw new BusinessRuleException("jobId", "This repaint's costing sheet is closed.");
        var mix = await MixCoreAsync(actor, job, r.FormulaId, r.Grams, r.AtHandover, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return mix.Id;
    }

    /// <summary>
    /// Records a mix inside the caller's transaction: the cost at today's base prices, the machine charge, and the base paint
    /// taken out of stock. Used by the paint mixing screen and by locking a costing sheet.
    /// </summary>
    internal async Task<PaintMix> MixCoreAsync(Actor actor, Job job, long formulaId, decimal grams, bool atHandover, CancellationToken ct)
    {
        var preview = await PreviewAsync(actor, formulaId, grams, ct);
        var (f, machine, bases) = await LoadFormulaAsync(formulaId, ct);
        var items = await Stock.LockAsync(db, bases.Values.Select(b => b.StockItemId), ct);
        var mix = new PaintMix
        {
            JobId = job.Id, MachineId = machine.Id, FormulaId = f.Id, ColourCode = f.ColourCode, ColourName = f.Name, Grams = preview.Grams,
            BaseCost = preview.BaseCost, ChargePerGram = preview.ChargePerGram, MachineCharge = preview.MachineCharge, Total = preview.Total,
            AtHandover = atHandover, At = clock.Now, By = actor.UserId,
            Lines = preview.Lines.Select(l => new PaintMixLine { BaseId = l.BaseId, Grams = l.Grams, PricePerKg = l.PricePerKg, Cost = l.Cost }).ToList(),
        };
        db.PaintMixes.Add(mix);
        var moves = new List<StockMovement>();
        foreach (var l in preview.Lines)
        {
            var item = items[bases[l.BaseId].StockItemId];
            try { moves.Add(Stock.Move(db, clock, actor, item, MovementType.PaintMix, -(l.Grams / 1000m), null, job.Id, WorkSection.Painting, $"{f.ColourCode} {preview.Grams:0} g", atHandover: atHandover)); }
            catch (BusinessRuleException) { throw new BusinessRuleException("grams", $"{l.Code} {l.Name} has only {item.QtyOnHand:0.###} kg in stock. Record the base paint received first."); }
        }
        await db.SaveChangesAsync(ct);
        var value = -moves.Sum(m => m.Value);
        if (value > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Paint mix {f.ColourCode}, {preview.Grams:0} g, {job.JobNo}", "paint_mix", mix.Id, job.Id,
                Ledger.Dr(Ledger.MaterialsCost, value), Ledger.Cr(Ledger.Stock, value));
        Audit.Add(db, clock, actor, "paint_mix", "paint_mix", mix.Id, after: new { f.ColourCode, preview.Grams, preview.Total }, jobId: job.Id);
        return mix;
    }

    /// <summary>The formula for a colour code as written on the costing sheet. Codes are matched without spaces or case.</summary>
    public async Task<PaintFormula?> FormulaForCodeAsync(string code, CancellationToken ct = default)
    {
        var key = ColourKey(code ?? "");
        if (key.Length == 0) return null;
        return await db.PaintFormulas.AsNoTracking()
            .Join(db.PaintMachines.Where(m => m.IsActive), f => f.MachineId, m => m.Id, (f, m) => f)
            .Where(f => f.ColourKey == key).OrderBy(f => f.MachineId).ThenBy(f => f.Id).FirstOrDefaultAsync(ct);
    }

    public const string TemplateSheet = "Formulas";
    public static readonly string[] TemplateColumns = ["Colour code", "Colour name", "Variant", "Base code", "Grams per 1000 g"];

    public async Task<byte[]> TemplateAsync(Actor actor, long machineId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PaintEdit);
        var bases = await db.PaintBases.AsNoTracking().Where(b => b.MachineId == machineId).OrderBy(b => b.Code).ToListAsync(ct);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(TemplateSheet);
        for (var i = 0; i < TemplateColumns.Length; i++) ws.Cell(1, i + 1).Value = TemplateColumns[i];
        ws.Row(1).Style.Font.Bold = true;
        ws.Cell(2, 1).Value = "070"; ws.Cell(2, 2).Value = "Toyota White Pearl"; ws.Cell(2, 3).Value = "Standard";
        ws.Cell(2, 4).Value = bases.FirstOrDefault()?.Code ?? "B01"; ws.Cell(2, 5).Value = 620;
        ws.Columns().AdjustToContents();
        var bs = wb.AddWorksheet("Base codes");
        bs.Cell(1, 1).Value = "Base code"; bs.Cell(1, 2).Value = "Name"; bs.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < bases.Count; i++) { bs.Cell(i + 2, 1).Value = bases[i].Code; bs.Cell(i + 2, 2).Value = bases[i].Name; }
        bs.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Reads formulas from the template: one row per base in a colour. All or nothing: if any row is wrong,
    /// nothing is saved and every problem is listed with its row number. A colour already on the machine is replaced.
    /// </summary>
    public async Task<ImportResult> ImportAsync(Actor actor, long machineId, Stream file, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PaintEdit);
        if (!await db.PaintMachines.AnyAsync(m => m.Id == machineId, ct)) throw new BusinessRuleException("machineId", "Choose the machine.");
        var bases = await db.PaintBases.AsNoTracking().Where(b => b.MachineId == machineId).ToDictionaryAsync(b => b.Code, ct);
        XLWorkbook wb;
        try { wb = new XLWorkbook(file); }
        catch (Exception) { throw new BusinessRuleException("file", "This is not an Excel file (.xlsx) the system can read."); }
        using (wb)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => w.Name == TemplateSheet) ?? wb.Worksheet(1);
            var header = Enumerable.Range(1, TemplateColumns.Length).Select(i => ws.Cell(1, i).GetString().Trim()).ToList();
            if (!header.SequenceEqual(TemplateColumns, StringComparer.OrdinalIgnoreCase))
                throw new BusinessRuleException("file", $"The first row must be: {string.Join(", ", TemplateColumns)}. Download the template to see the layout.");
            var errors = new List<string>();
            var rows = new List<(string Code, string Name, string Variant, PaintBase Base, decimal Grams)>();
            var last = ws.LastRowUsed()?.RowNumber() ?? 1;
            if (last > 20001) throw new BusinessRuleException("file", "The file has more than 20,000 rows. Split it into smaller files.");
            for (var r = 2; r <= last; r++)
            {
                var code = ws.Cell(r, 1).GetString().Trim();
                var baseCode = ws.Cell(r, 4).GetString().Trim().ToUpperInvariant();
                if (code.Length == 0 && baseCode.Length == 0) continue;
                if (code.Length == 0 || code.Length > 40) { errors.Add($"Row {r}: colour code is missing or too long."); continue; }
                if (!bases.TryGetValue(baseCode, out var b)) { errors.Add($"Row {r}: base {baseCode} is not set up on this machine."); continue; }
                var cell = ws.Cell(r, 5);
                if (!cell.TryGetValue<decimal>(out var grams) || grams <= 0 || grams > 1000) { errors.Add($"Row {r}: grams per 1000 g must be a number between 0 and 1000."); continue; }
                rows.Add((code, Truncate(ws.Cell(r, 2).GetString().Trim(), 100), Truncate(ws.Cell(r, 3).GetString().Trim(), 40), b, Math.Round(grams, 4)));
            }
            var groups = rows.GroupBy(x => (Key: ColourKey(x.Code), x.Variant)).ToList();
            foreach (var g in groups)
            {
                if (g.Key.Key.Length == 0) errors.Add($"Colour code {g.First().Code} has no letters or digits.");
                var dup = g.GroupBy(x => x.Base.Code).FirstOrDefault(x => x.Count() > 1);
                if (dup is not null) errors.Add($"Colour {g.First().Code} {g.Key.Variant}: base {dup.Key} is listed twice.");
                var sum = g.Sum(x => x.Grams);
                if (sum is < 990 or > 1010) errors.Add($"Colour {g.First().Code} {g.Key.Variant}: amounts add up to {sum:0.##} g, not 1000 g.");
            }
            if (errors.Count > 0) return new ImportResult(0, 0, errors.Take(50).ToList());
            if (groups.Count == 0) throw new BusinessRuleException("file", "No formulas found in the file.");

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var existing = await db.PaintFormulas.Include(f => f.Lines).Where(f => f.MachineId == machineId).ToListAsync(ct);
            foreach (var g in groups)
            {
                var f = existing.FirstOrDefault(e => e.ColourKey == g.Key.Key && e.Variant == g.Key.Variant);
                if (f is null) { f = new PaintFormula { MachineId = machineId, ColourKey = g.Key.Key, Variant = g.Key.Variant }; db.PaintFormulas.Add(f); }
                else db.PaintFormulaLines.RemoveRange(f.Lines);
                f.ColourCode = g.First().Code;
                f.Name = g.First().Name;
                f.ImportedAt = clock.Now;
                f.Lines = g.Select(x => new PaintFormulaLine { BaseId = x.Base.Id, GramsPer1000 = x.Grams }).ToList();
            }
            Audit.Add(db, clock, actor, "import_formulas", "paint_machine", machineId, after: new { formulas = groups.Count, lines = rows.Count });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new ImportResult(groups.Count, rows.Count, []);
        }
    }

    private static string Truncate(string s, int n) => s.Length > n ? s[..n] : s;
}
