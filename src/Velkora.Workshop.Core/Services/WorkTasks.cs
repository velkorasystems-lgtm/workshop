using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// One tick item. Report is DR or TR when the assessor asked for a dismantle report or a test run on the line. Bill is the
/// bill the line is on (Claim 1, Claim 2, Customer). Waiting is true while the assessor has not decided the line yet.
/// </summary>
public sealed record WorkTask(string Key, string Text, bool Done, DateTimeOffset? DoneAt, string Report = "", string Bill = "", bool Waiting = false,
    int? LineNo = null, string Estimate = "");

/// <summary>Where a job is in the workshop. Worked out from the estimate and the work order, never stored.</summary>
/// <summary>Where a job is. WaitingQc is no longer produced (QC removed in 1.1.0) and kept so old values still read.</summary>
public enum Stage { NoWorkOrder, WithAssessor, Parts, Denting, Painting, Mechanical, WaitingQc, Ready }

/// <summary>
/// Turns the estimate and the car diagram into the tick list for each work order section.
/// Lines the assessor refused (US, NN, deleted) are left out. Lines not yet assessed stay in,
/// so work allowed before approval can still be ticked.
/// </summary>
public static class WorkTasks
{
    public static IReadOnlyList<WorkTask> Build(WorkSection section, IEnumerable<LineOutcome> lines, Job job,
        IEnumerable<WorkTaskDone> done, IReadOnlyDictionary<long, string>? reports = null)
    {
        var doneMap = done.ToDictionary(d => d.TaskKey, d => d.DoneAt);
        // Where each line sits: its estimate, bill, number and car panel.
        var info = job.Estimates.SelectMany(e => e.Lines.Select(l => (l, e))).ToDictionary(x => x.l.Id, x => (Line: x.l, Est: x.e, Bill: Bills.Name(job, Bills.Of(job, x.e))));
        long? IdOf(string key) => key.Length > 1 && key[0] is 'L' or 'F' && long.TryParse(key[1..], out var id) ? id : null;
        string Rep(string key) => IdOf(key) is { } id && reports is not null ? reports.GetValueOrDefault(id, "") : "";
        var live = lines.Where(l => !l.State.IsOut()).OrderBy(l => l.LineNo).ToList();
        // A DR part already taken off that the assessor does not replace (use same, not necessary, not approved) goes back on.
        bool WasDr(long id) => (reports?.GetValueOrDefault(id) ?? (info.TryGetValue(id, out var x) ? x.Line.Report : "")) == "DR";
        var refit = lines.Where(l => l.State == LineState.NotAllowed && l.EffectiveSection == Section.Parts && WasDr(l.LineId)
                && l.Code is AssessorCode.UseSame or AssessorCode.NotNecessary or AssessorCode.NotApproved)
            .OrderBy(l => l.LineNo).ToList();
        static string Why(AssessorCode? c) => c switch { AssessorCode.UseSame => "use same", AssessorCode.NotNecessary => "not necessary", _ => "not approved" };
        var items = new List<(string Key, string Text)>();
        // Parts are fitted by the denting team on body work. A mechanical job (mechanical work only, no claim or bodywork)
        // has its parts fitted by the mechanics, so the fitting goes on the mechanical repair section instead.
        var bodyWork = !IsMechanicalJob(job);
        switch (section)
        {
            case WorkSection.Denting:
                items.AddRange(live.Where(l => l.EffectiveSection == Section.Repair).Select(l => ($"L{l.LineId}", $"{l.Description}, repair")));
                if (bodyWork)
                {
                    items.AddRange(live.Where(l => l.EffectiveSection == Section.Parts).Select(l => ($"F{l.LineId}", $"Fit {l.Description}")));
                    items.AddRange(refit.Select(l => ($"F{l.LineId}", $"Refit {l.Description}, {Why(l.Code)}")));
                }
                var rr = live.Where(l => l.EffectiveSection == Section.RemoveRefit).ToList();
                if (rr.Count == 1) items.Add(("RR", rr[0].Description.StartsWith("Remove and refit", StringComparison.OrdinalIgnoreCase) ? rr[0].Description : $"Remove and refit {rr[0].Description}"));
                else if (rr.Count > 1) items.Add(("RR", $"Remove and refit, {rr.Count} items"));
                break;
            case WorkSection.Painting:
                // One tick per paint line, so each is tied to its bill. Ticks made against a car panel before 1.5.0 still count.
                foreach (var l in live.Where(l => l.EffectiveSection == Section.Paint))
                {
                    var panel = info.TryGetValue(l.LineId, out var x) ? x.Line.PanelId : "";
                    var work = info.TryGetValue(l.LineId, out var y) ? y.Line.PanelWork : null;
                    if (!doneMap.ContainsKey($"L{l.LineId}") && panel.Length > 0 && doneMap.TryGetValue($"{(work == PanelWork.TouchUp ? 'T' : 'P')}{panel}", out var old))
                        doneMap[$"L{l.LineId}"] = old;
                    items.Add(($"L{l.LineId}", work == PanelWork.TouchUp ? $"Touch-up, {l.Description}" : l.Description));
                }
                break;
            case WorkSection.SpareParts:
                items.AddRange(live.Where(l => l.EffectiveSection == Section.Parts).Select(l => ($"L{l.LineId}", l.Description)));
                items.AddRange(refit.Select(l => ($"L{l.LineId}", $"Refit {l.Description}, {Why(l.Code)}")));
                break;
            case WorkSection.Mechanical:
                items.AddRange(live.Where(l => l.EffectiveSection == Section.Mechanical).Select(l => ($"L{l.LineId}", l.Description)));
                if (!bodyWork)
                {
                    items.AddRange(live.Where(l => l.EffectiveSection == Section.Parts).Select(l => ($"F{l.LineId}", $"Fit {l.Description}")));
                    items.AddRange(refit.Select(l => ($"F{l.LineId}", $"Refit {l.Description}, {Why(l.Code)}")));
                }
                break;
            default:
                items.AddRange(live.Where(l => l.EffectiveSection == Section.Misc).Select(l => ($"L{l.LineId}", l.Description)));
                break;
        }
        var states = live.ToDictionary(l => l.LineId, l => l.State);
        return items.Select(i =>
        {
            var id = IdOf(i.Key);
            var where = id is { } x && info.TryGetValue(x, out var w) ? w : default;
            var waiting = id is { } y && states.TryGetValue(y, out var st) && st is LineState.NotAssessed or LineState.Pending;
            // DR and TR show only until the assessor decides the line; after that it is ordinary work.
            return new WorkTask(i.Key, i.Text, doneMap.ContainsKey(i.Key), doneMap.TryGetValue(i.Key, out var at) ? at : null, waiting ? Rep(i.Key) : "",
                where.Bill ?? "", waiting, where.Line?.LineNo, where.Est?.Label ?? "");
        }).ToList();
    }

    /// <summary>A job of mechanical work only: no insurance claim and no personal bodywork. Its parts are fitted by the mechanics.</summary>
    public static bool IsMechanicalJob(Job job) =>
        job.Categories == JobCategory.Mechanical || (job.Categories == JobCategory.None && job.JobType == JobType.Mechanical);

    /// <summary>Share of the tick list done, 0 to 100. With no list, the section status decides.</summary>
    public static int Progress(IReadOnlyList<WorkTask> tasks, SectionStatus status)
    {
        if (status >= SectionStatus.Done) return 100;
        if (tasks.Count == 0) return status == SectionStatus.InProgress ? 50 : 0;
        return (int)Math.Floor(100.0 * tasks.Count(t => t.Done) / tasks.Count);
    }

    private static readonly WorkSection[] WorkOrder = [WorkSection.Denting, WorkSection.Painting, WorkSection.Mechanical, WorkSection.SpareParts, WorkSection.Misc];
    private static readonly WorkSection[] WaitOrder = [WorkSection.SpareParts, WorkSection.Denting, WorkSection.Painting, WorkSection.Mechanical, WorkSection.Misc];

    public static Stage StageOf(WorkSection s) => s switch
    {
        WorkSection.Denting => Stage.Denting, WorkSection.Painting => Stage.Painting,
        // Miscellaneous work is done alongside the mechanical work; only the spare parts section means waiting for parts.
        WorkSection.SpareParts => Stage.Parts, _ => Stage.Mechanical,
    };

    /// <summary>The section the job is in now, and since when.</summary>
    public static (Stage Stage, WorkOrderSection? Section, DateTimeOffset Since) StageOf(Job job, bool mainAssessed, DateTimeOffset? mainCreatedAt,
        IReadOnlyList<WorkOrderSection> sections)
    {
        if (job.Status == JobStatus.Completed || (sections.Count > 0 && sections.All(s => s.Status >= SectionStatus.Done)))
            return (Stage.Ready, null, sections.Select(s => s.DoneAt).Max() ?? job.VehicleInAt);
        var working = WorkOrder.Select(w => sections.FirstOrDefault(s => s.Section == w && s.Status == SectionStatus.InProgress)).FirstOrDefault(s => s is not null);
        if (working is not null) return (StageOf(working.Section), working, working.StartedAt ?? job.VehicleInAt);
        var withAssessor = job.JobType == JobType.Insurance && !mainAssessed && !job.WorkAllowedBeforeApproval;
        if (withAssessor)
            return (Stage.WithAssessor, null, mainCreatedAt ?? job.VehicleInAt);
        var lastDone = sections.Select(s => s.DoneAt).Max();
        if (sections.Count == 0) return (Stage.NoWorkOrder, null, job.VehicleInAt);
        var next = WaitOrder.Select(w => sections.FirstOrDefault(s => s.Section == w && s.Status == SectionStatus.NotStarted)).First(s => s is not null)!;
        var since = new[] { job.VehicleInAt, lastDone ?? job.VehicleInAt, next.CreatedAt }.Max();
        return (StageOf(next.Section), next, since);
    }

    public static string StageName(Stage s) => s switch
    {
        Stage.NoWorkOrder => "No work order", Stage.WithAssessor => "With assessor", Stage.Parts => "Parts",
        Stage.Denting => "Denting", Stage.Painting => "Painting", Stage.Mechanical => "Mechanical",
        Stage.WaitingQc => "Waiting QC", _ => "Ready",
    };
}
