using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Api;

public static class Endpoints
{
    public static void MapApi(this WebApplication app)
    {
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok", version = AppInfo.Version }));

        // Garage name and logo for the sign in page and printouts. Nothing else is public.
        // Public: what the sign in page shows before anyone has signed in. Nothing private here.
        app.MapGet("/api/garage", async (MasterService m) => { var p = await m.ProfileAsync(); return new { p.Name, p.SignInTagline, p.SignInServices }; });
        app.MapGet("/api/garage/logo", async (int? slot, WorkOrderService w, HttpContext ctx) =>
        {
            // The two logos are public for the sign in page; the letterheads and the dealer's logo only for someone signed in.
            var want = slot is 2 or 3 or 4 or 5 ? slot.Value : WorkOrderService.LogoSlot;
            if (want is not (WorkOrderService.LogoSlot or WorkOrderService.MenuLogo) && !ctx.SignedIn()) return Results.NotFound();
            var logo = await w.LogoAsync(ctx.RequestAborted, want);
            if (logo is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.File(logo.Bytes, logo.ContentType, lastModified: logo.UpdatedAt);
        });

        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/sign-in", async (SignInBody body, HttpContext ctx, AuthService svc, TenantContext t) =>
        {
            var r = await svc.SignInAsync(body.Username, body.Password, ctx.Ip(), ctx.Request.Headers.UserAgent.ToString(), ctx.RequestAborted);
            if (!r.Ok) return Results.Json(Errors.Body("sign_in", null, r.Error!), statusCode: 401);
            ctx.Response.Cookies.Append(Http.SessionCookie, r.Token!, new CookieOptions
            {
                HttpOnly = true,
                // Behind the HTTPS proxy in production the cookie is always marked secure, whatever scheme reached the app.
                Secure = ctx.Request.IsHttps || !ctx.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment(),
                SameSite = SameSiteMode.Lax,
                Path = "/",
                // Without "keep me signed in" the cookie ends when the browser closes. The server session ends on its own rules either way.
                MaxAge = body.KeepSignedIn ? AuthService.MaxSession : null,
            });
            return Results.Ok(new { ok = true });
        }).RequireRateLimiting("sign-in");

        auth.MapPost("/sign-out", async (HttpContext ctx, AuthService svc) =>
        {
            ctx.Request.Cookies.TryGetValue(Http.SessionCookie, out var token);
            await svc.SignOutAsync(token, ctx.RequestAborted);
            ctx.Response.Cookies.Delete(Http.SessionCookie, new CookieOptions { Path = "/" });
            return Results.Ok(new { ok = true });
        });

        var api = app.MapGroup("/api").AddEndpointFilter(async (fc, next) =>
        {
            if (fc.HttpContext.SignedIn()) return await next(fc);
            return Results.Json(Errors.Body("signed_out", null, "Please sign in."), statusCode: 401);
        });

        api.MapGet("/me", async (HttpContext ctx, MasterService m) =>
        {
            var a = ctx.Actor();
            var p = await m.ProfileAsync(ctx.RequestAborted);
            return new MeDto(a.UserId, a.Name, a.Role.ToString(), Velkora.Workshop.Core.Rules.Permissions.For(a), p.Name);
        });

        api.MapGet("/home", (HttpContext ctx, WorkshopService w) => w.HomeAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/board", (HttpContext ctx, WorkshopService w) => w.BoardAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/live", (HttpContext ctx, WorkshopService w) => w.LiveAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/my-jobs", (HttpContext ctx, WorkshopService w) => w.MyJobsAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/estimates", (string? state, HttpContext ctx, WorkshopService w) => w.EstimatesAsync(ctx.Actor(), state, ctx.RequestAborted));
        api.MapGet("/activity-log", (DateOnly? from, DateOnly? to, string? jobNo, long? before, int? take, HttpContext ctx, WorkshopService w) =>
            w.LogAsync(ctx.Actor(), from, to, jobNo, before, take ?? 100, ctx.RequestAborted));
        api.MapGet("/jobs/{id:long}/activity", (long id, int? take, HttpContext ctx, WorkshopService w) => w.ActivityAsync(ctx.Actor(), id, take ?? 30, ctx.RequestAborted));
        api.MapPost("/work-sections/{id:long}/tasks", (long id, TickBody body, HttpContext ctx, WorkshopService w) =>
            w.TickAsync(ctx.Actor(), id, body.Key ?? "", body.Done, ctx.RequestAborted));
        api.MapPost("/work-sections/{id:long}/status", async (long id, MoveBody body, HttpContext ctx, WorkshopService w) =>
        {
            await w.MoveAsync(ctx.Actor(), id, body.Version, body.Status, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        // Customers, vehicles, insurers
        api.MapGet("/customers", async (string? q, HttpContext ctx, MasterService m) =>
            (await m.SearchCustomersAsync(ctx.Actor(), q, ctx.RequestAborted)).Select(c => new CustomerDto(c.Id, c.Name, c.Phone, c.Address)));
        api.MapGet("/customer-list", (string? q, HttpContext ctx, CustomerService c) => c.ListAsync(ctx.Actor(), q, ctx.RequestAborted));
        api.MapGet("/customers/{id:long}", (long id, HttpContext ctx, CustomerService c) => c.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPut("/customers/{id:long}", async (long id, CustomerInput body, HttpContext ctx, CustomerService c) =>
        {
            var x = await c.UpdateAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return new CustomerDto(x.Id, x.Name, x.Phone, x.Address);
        });
        api.MapGet("/vehicles", (string? q, HttpContext ctx, MasterService m) => m.SearchVehiclesAsync(ctx.Actor(), q, ctx.RequestAborted));
        api.MapGet("/vehicles/{plate}", async (string plate, HttpContext ctx, MasterService m) =>
            await m.FindVehicleAsync(ctx.Actor(), plate, ctx.RequestAborted) is { } v ? Results.Ok(v) : Results.NotFound());
        api.MapGet("/insurers", async (HttpContext ctx, MasterService m) =>
            (await m.InsurersAsync(ctx.Actor(), ctx.RequestAborted)).Select(i => new InsurerDto(i.Id, i.Name, i.IsActive, i.Address)));
        api.MapPost("/insurers", async (NameBody body, HttpContext ctx, MasterService m) =>
        {
            var i = await m.AddInsurerAsync(ctx.Actor(), body.Name, ctx.RequestAborted);
            return new InsurerDto(i.Id, i.Name, i.IsActive, i.Address);
        });
        api.MapPost("/jobs/{id:long}/letters", async (long id, LetterBody body, HttpContext ctx, MasterService m) =>
            { await m.RecordLetterAsync(ctx.Actor(), id, body.Kind, body.Parts, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPut("/insurers/{id:long}", async (long id, InsurerInput body, HttpContext ctx, MasterService m) =>
        {
            var i = await m.SaveInsurerAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return new InsurerDto(i.Id, i.Name, i.IsActive, i.Address);
        });

        // Jobs
        api.MapGet("/jobs", (string? q, JobStatus? status, string? flag, int? page, int? size, DateOnly? from, DateOnly? to, HttpContext ctx, JobService s) =>
            s.ListAsync(ctx.Actor(), q, status, page ?? 1, size ?? 25, ctx.RequestAborted, flag == "wba", flag == "open", from, to));
        api.MapPost("/jobs/{id:long}/delete", async (long id, DeleteJobBody body, HttpContext ctx, JobService s) =>
        {
            await s.DeleteAsync(ctx.Actor(), id, body.Reason, ctx.RequestAborted);
            return Results.NoContent();
        });
        api.MapPost("/jobs", async (CreateJobRequest body, HttpContext ctx, JobService s) =>
        {
            var job = await s.CreateAsync(ctx.Actor(), body, ctx.RequestAborted);
            return Results.Ok(new { job.Id, job.JobNo });
        });
        api.MapGet("/jobs/{id:long}", async (long id, HttpContext ctx, JobQueries q) => Map.Job(await q.GetAsync(ctx.Actor(), id, ctx.RequestAborted)));
        api.MapPut("/jobs/{id:long}", async (long id, UpdateJobRequest body, HttpContext ctx, JobService s, JobQueries q) =>
        {
            await s.UpdateAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Map.Job(await q.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        });
        api.MapPut("/jobs/{id:long}/parties", async (long id, JobPartiesInput body, HttpContext ctx, JobService s) =>
            { await s.SetPartiesAsync(ctx.Actor(), id, body, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/jobs/{id:long}/repaint", async (long id, RepaintBody body, HttpContext ctx, JobService s) =>
            new { id = (await s.CreateRepaintAsync(ctx.Actor(), id, body.Note, body.Panels, ctx.RequestAborted)).Id });
        api.MapPost("/jobs/{id:long}/work-before-approval", async (long id, WorkBeforeApprovalRequest body, HttpContext ctx, JobService s, JobQueries q) =>
        {
            await s.SetWorkBeforeApprovalAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Map.Job(await q.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        });
        api.MapPut("/jobs/{id:long}/panels", async (long id, SavePanelsRequest body, HttpContext ctx, JobQueries q) =>
        {
            await q.SavePanelsAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Map.Job(await q.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        });
        api.MapPost("/jobs/{id:long}/supplementaries", async (long id, HttpContext ctx, EstimateService s) =>
        {
            var paid = ctx.Request.Query["paidByCustomer"] == "true";
            long? claim = long.TryParse(ctx.Request.Query["claim"], out var c) ? c : null;
            var e = await s.AddSupplementaryAsync(ctx.Actor(), id, ctx.RequestAborted, paid, claim);
            return Results.Ok(new { e.Id, e.EstimateNo });
        });
        api.MapGet("/estimate-suggestions", (string? q, Section? section, HttpContext ctx, EstimateService s) => s.SuggestAsync(ctx.Actor(), q, section, ctx.RequestAborted));
        api.MapGet("/suggest", (string? field, string? q, HttpContext ctx, SuggestService s) => s.SuggestAsync(ctx.Actor(), field ?? "", q, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/claims", async (long id, NewClaimInput body, HttpContext ctx, EstimateService s) =>
        {
            var e = await s.AddClaimAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { e.Id, e.EstimateNo });
        });

        // Estimates and assessor revisions
        api.MapGet("/estimates/{id:long}", async (long id, HttpContext ctx, EstimateService s) => await EstimateDto(s, ctx, id));
        api.MapPut("/estimates/{id:long}/advisor", async (long id, AdvisorBody body, HttpContext ctx, EstimateService s) =>
        {
            await s.SetAdvisorAsync(ctx.Actor(), id, body.AdvisorId, ctx.RequestAborted);
            return await EstimateDto(s, ctx, id);
        });
        api.MapPost("/estimates/{id:long}/lines", async (long id, LineInput body, HttpContext ctx, EstimateService s) =>
        {
            await s.AddLineAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await EstimateDto(s, ctx, id);
        });
        api.MapPut("/lines/{id:long}", async (long id, LineInput body, HttpContext ctx, EstimateService s) =>
        {
            var line = await s.UpdateLineAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await EstimateDto(s, ctx, line.EstimateId);
        });
        api.MapDelete("/lines/{id:long}", async (long id, HttpContext ctx, EstimateService s) =>
        {
            await s.DeleteLineAsync(ctx.Actor(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/estimates/{id:long}/revisions", async (long id, RevisionHeader body, HttpContext ctx, EstimateService s) =>
        {
            await s.StartRevisionAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await EstimateDto(s, ctx, id);
        });
        api.MapPut("/revisions/{id:long}", async (long id, SaveRevisionRequest body, HttpContext ctx, EstimateService s) =>
        {
            var rev = await s.SaveRevisionAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await EstimateDto(s, ctx, rev.EstimateId);
        });
        api.MapPost("/revisions/{id:long}/lock", async (long id, VersionBody body, HttpContext ctx, EstimateService s) =>
        {
            var rev = await s.LockRevisionAsync(ctx.Actor(), id, body.Version, ctx.RequestAborted);
            return await EstimateDto(s, ctx, rev.EstimateId);
        });
        api.MapDelete("/revisions/{id:long}", async (long id, HttpContext ctx, EstimateService s) =>
        {
            await s.DiscardRevisionAsync(ctx.Actor(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        // Purchasing
        api.MapGet("/suppliers", (HttpContext ctx, PurchasingService p) => p.SuppliersAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/suppliers", async (SupplierInput body, HttpContext ctx, PurchasingService p) =>
            { var s = await p.SaveSupplierAsync(ctx.Actor(), null, body, ctx.RequestAborted); return new { s.Id, s.Name }; });
        api.MapPut("/suppliers/{id:long}", async (long id, SupplierInput body, HttpContext ctx, PurchasingService p) =>
            { var s = await p.SaveSupplierAsync(ctx.Actor(), id, body, ctx.RequestAborted); return new { s.Id, s.Name }; });
        api.MapGet("/purchasing", (HttpContext ctx, PurchasingService p) => p.OverviewAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/jobs/{id:long}/purchasing", (long id, HttpContext ctx, PurchasingService p) => p.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapGet("/jobs/{id:long}/dr", (long id, HttpContext ctx, JobQueries q) => q.DrPartsAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPut("/jobs/{id:long}/quotes", async (long id, QuotesBody body, HttpContext ctx, PurchasingService p) =>
        {
            await p.SaveQuotesAsync(ctx.Actor(), id, body.Quotes, ctx.RequestAborted);
            return await p.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapPost("/jobs/{id:long}/purchase-orders", (long id, CreateOrderRequest body, HttpContext ctx, PurchasingService p) =>
            p.CreateOrderAsync(ctx.Actor(), id, body, ctx.RequestAborted));
        api.MapGet("/purchase-orders/{id:long}", (long id, HttpContext ctx, PurchasingService p) => p.GetOrderAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/purchase-orders/{id:long}/cancel", (long id, HttpContext ctx, PurchasingService p) => p.CancelOrderAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapGet("/suppliers/{id:long}/bills", (long id, HttpContext ctx, PurchasingService p) => p.SupplierBillsAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/quotations", (long id, SendQuotationRequest body, HttpContext ctx, PurchasingService p) =>
            p.SendQuotationAsync(ctx.Actor(), id, body, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/assessor-prices", (long id, AssessorPricesRequest body, HttpContext ctx, PurchasingService p) =>
            p.RecordAssessorPricesAsync(ctx.Actor(), id, body, ctx.RequestAborted));
        api.MapPut("/jobs/{id:long}/purchases", async (long id, SavePurchasesRequest body, HttpContext ctx, PurchasingService p) =>
        {
            await p.SavePurchasesAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await p.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapPost("/bills/{id:long}/pay", async (long id, PayBillRequest body, HttpContext ctx, PurchasingService p) =>
        {
            await p.PayAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/bills/{id:long}/cancel", async (long id, ReasonBody body, HttpContext ctx, PurchasingService p) =>
        {
            await p.CancelBillAsync(ctx.Actor(), id, body.Reason, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        // Stores
        api.MapGet("/stores", (HttpContext ctx, StoresService st) => st.OverviewAsync(ctx.Actor(), ctx.RequestAborted));
        // Repaints: the repaint costing sheet, what the painters bear, and the list of repaints.
        api.MapGet("/repaints", (HttpContext ctx, RepaintService rp) => rp.ListAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/jobs/{id:long}/repaint-sheet", (long id, HttpContext ctx, RepaintService rp) => rp.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPut("/jobs/{id:long}/repaint-sheet", async (long id, RepaintSave body, HttpContext ctx, RepaintService rp) =>
        {
            await rp.SaveAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await rp.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapPost("/jobs/{id:long}/repaint-sheet/decide", async (long id, RepaintDecide body, HttpContext ctx, RepaintService rp) =>
        {
            await rp.DecideAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await rp.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapPost("/jobs/{id:long}/repaint-sheet/write-off", async (long id, RepaintClose body, HttpContext ctx, RepaintService rp) =>
        {
            await rp.WriteOffAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await rp.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });

        // Salvage: old parts kept after repairs, sold as the garage's own income or scrapped.
        api.MapGet("/salvage", (bool? all, long? jobId, HttpContext ctx, SalvageService sv) => sv.ListAsync(ctx.Actor(), all == true, ctx.RequestAborted, jobId));
        api.MapPost("/salvage", async (SalvageInput body, HttpContext ctx, SalvageService sv) =>
        {
            var item = await sv.AddAsync(ctx.Actor(), body, ctx.RequestAborted);
            return Results.Ok(new { item.Id });
        });
        api.MapPost("/salvage/{id:long}/sell", async (long id, SalvageSale body, HttpContext ctx, SalvageService sv) =>
        {
            await sv.SellAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/salvage/{id:long}/scrap", async (long id, SalvageClose body, HttpContext ctx, SalvageService sv) =>
        {
            await sv.ScrapAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/salvage/{id:long}/undo", async (long id, SalvageClose body, HttpContext ctx, SalvageService sv) =>
        {
            await sv.UndoAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapGet("/stock-items", (HttpContext ctx, StoresService st) => st.ItemsAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/stock-items", async (StockItemInput body, HttpContext ctx, StoresService st) =>
            { var i = await st.SaveItemAsync(ctx.Actor(), null, body, ctx.RequestAborted); return new { i.Id }; });
        api.MapPut("/stock-items/{id:long}", async (long id, StockItemInput body, HttpContext ctx, StoresService st) =>
            { var i = await st.SaveItemAsync(ctx.Actor(), id, body, ctx.RequestAborted); return new { i.Id, i.Applied }; });
        api.MapGet("/stock-item-changes", (HttpContext ctx, StoresService st) => st.ItemChangesAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/stock-item-changes/{id:long}/approve", async (long id, NoteBody body, HttpContext ctx, StoresService st) =>
            { await st.DecideChangeAsync(ctx.Actor(), id, true, body.Note, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/stock-item-changes/{id:long}/reject", async (long id, NoteBody body, HttpContext ctx, StoresService st) =>
            { await st.DecideChangeAsync(ctx.Actor(), id, false, body.Note, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/stores/goods-received", async (GoodsReceivedRequest body, HttpContext ctx, StoresService st) =>
            { await st.GoodsReceivedAsync(ctx.Actor(), body, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/stores/issue", async (IssueInput body, HttpContext ctx, StoresService st) =>
            { await st.IssueAsync(ctx.Actor(), body, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/stores/adjust", async (AdjustInput body, HttpContext ctx, StoresService st) =>
            { await st.AdjustAsync(ctx.Actor(), body, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/stock-items/{id:long}/rate", async (long id, RateBody body, HttpContext ctx, StoresService st) =>
            { var applied = await st.RateChangeAsync(ctx.Actor(), id, body.UnitCost, body.Reason, ctx.RequestAborted); return Results.Ok(new { ok = true, applied }); });
        api.MapPost("/stores/opening-stock", async (OpeningBody body, HttpContext ctx, StoresService st) =>
            { await st.OpeningStockAsync(ctx.Actor(), body.Lines ?? [], ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/material-requests", async (RequestInput body, HttpContext ctx, StoresService st) =>
            new { id = await st.RequestAsync(ctx.Actor(), body, ctx.RequestAborted) });
        api.MapPost("/material-requests/{id:long}/issue", async (long id, VersionBody body, HttpContext ctx, StoresService st) =>
            { await st.IssueRequestAsync(ctx.Actor(), id, body.Version, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/material-requests/{id:long}/approve", async (long id, VersionBody body, HttpContext ctx, StoresService st) =>
            { await st.ApproveAsync(ctx.Actor(), id, body.Version, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/material-requests/{id:long}/hold", async (long id, VersionNoteBody body, HttpContext ctx, StoresService st) =>
            { await st.HoldAsync(ctx.Actor(), id, body.Version, false, body.Note, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/material-requests/{id:long}/refuse", async (long id, VersionNoteBody body, HttpContext ctx, StoresService st) =>
            { await st.HoldAsync(ctx.Actor(), id, body.Version, true, body.Note, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/bill-lines/{id:long}/receive", async (long id, HttpContext ctx, StoresService st) =>
            { await st.ReceivePartAsync(ctx.Actor(), id, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/bill-lines/{id:long}/allocate", async (long id, HttpContext ctx, StoresService st) =>
            { await st.AllocatePartAsync(ctx.Actor(), id, ctx.RequestAborted); return Results.Ok(new { ok = true }); });

        // Paint
        api.MapGet("/paint/machines", (HttpContext ctx, PaintService p) => p.MachinesAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/paint/machines", async (MachineInput body, HttpContext ctx, PaintService p) =>
            { var m = await p.SaveMachineAsync(ctx.Actor(), null, body, ctx.RequestAborted); return new { m.Id }; });
        api.MapPut("/paint/machines/{id:long}", async (long id, MachineInput body, HttpContext ctx, PaintService p) =>
            { var m = await p.SaveMachineAsync(ctx.Actor(), id, body, ctx.RequestAborted); return new { m.Id }; });
        api.MapGet("/paint/machines/{id:long}/bases", (long id, HttpContext ctx, PaintService p) => p.BasesAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/paint/bases", async (BaseInput body, HttpContext ctx, PaintService p) =>
            { var b = await p.AddBaseAsync(ctx.Actor(), body, ctx.RequestAborted); return new { b.Id }; });
        api.MapPut("/paint/prices", async (PricesBody body, HttpContext ctx, PaintService p) =>
            { await p.UpdatePricesAsync(ctx.Actor(), body.Prices, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapGet("/paint/machines/{id:long}/formulas", (long id, string? q, HttpContext ctx, PaintService p) => p.FindAsync(ctx.Actor(), id, q, ctx.RequestAborted));
        api.MapGet("/paint/formulas/{id:long}/preview", (long id, decimal grams, HttpContext ctx, PaintService p) => p.PreviewAsync(ctx.Actor(), id, grams, ctx.RequestAborted));
        api.MapPost("/paint/mixes", async (MixInput body, HttpContext ctx, PaintService p) =>
            new { id = await p.RecordMixAsync(ctx.Actor(), body, ctx.RequestAborted) });
        api.MapGet("/paint/machines/{id:long}/template", async (long id, HttpContext ctx, PaintService p) =>
            Results.File(await p.TemplateAsync(ctx.Actor(), id, ctx.RequestAborted), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "paint-formula-template.xlsx"));
        api.MapPost("/paint/machines/{id:long}/import", async (long id, HttpContext ctx, PaintService p) =>
        {
            if (!ctx.Request.HasFormContentType) return Results.Json(Errors.Body("bad_request", "file", "Send the file as a form upload."), statusCode: 400);
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.GetFile("file");
            if (file is null) return Results.Json(Errors.Body("rule", "file", "Choose the Excel file."), statusCode: 400);
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ctx.RequestAborted);
            ms.Position = 0;
            return Results.Ok(await p.ImportAsync(ctx.Actor(), id, ms, ctx.RequestAborted));
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(10 * 1024 * 1024));

        // Costing sheets
        api.MapGet("/jobs/{id:long}/costing", (long id, HttpContext ctx, CostingService c) => c.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPut("/jobs/{id:long}/costing", async (long id, CostSheetSave body, HttpContext ctx, CostingService c) =>
            { await c.SaveAsync(ctx.Actor(), id, body, ctx.RequestAborted); return await c.GetAsync(ctx.Actor(), id, ctx.RequestAborted); });
        api.MapPost("/jobs/{id:long}/costing/lock", async (long id, VersionBody body, HttpContext ctx, CostingService c) =>
            { await c.LockAsync(ctx.Actor(), id, body.Version, ctx.RequestAborted); return await c.GetAsync(ctx.Actor(), id, ctx.RequestAborted); });
        api.MapGet("/settings/cost-sheet-rows", (HttpContext ctx, CostingService c) => c.RowsAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPut("/settings/cost-sheet-rows", async (List<CostRowInput> body, HttpContext ctx, CostingService c) =>
            { await c.SaveRowsAsync(ctx.Actor(), body, ctx.RequestAborted); return await c.RowsAsync(ctx.Actor(), ctx.RequestAborted); });
        api.MapPost("/settings/cost-sheet-rows/make-stock-items", async (HttpContext ctx, CostingService c) =>
            new { made = await c.MakeStockItemsAsync(ctx.Actor(), ctx.RequestAborted) });

        // Invoices, receipts and money out
        api.MapGet("/jobs/{id:long}/invoicing", (long id, HttpContext ctx, MoneyService m) => m.ReadinessAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/invoices", async (long id, CreateInvoiceRequest body, HttpContext ctx, MoneyService m) =>
            new { id = await m.CreateInvoiceAsync(ctx.Actor(), id, body, ctx.RequestAborted) });
        api.MapPost("/jobs/{id:long}/advances", async (long id, AdvanceInput body, HttpContext ctx, MoneyService m) =>
            new { id = await m.AdvanceAsync(ctx.Actor(), id, body, ctx.RequestAborted) });
        api.MapGet("/invoices", (string? state, HttpContext ctx, MoneyService m) => m.ListAsync(ctx.Actor(), state, ctx.RequestAborted));
        api.MapGet("/invoices/{id:long}", async (long id, HttpContext ctx, MoneyService m) => Map.Invoice(await m.GetAsync(ctx.Actor(), id, ctx.RequestAborted)));
        api.MapPost("/invoices/{id:long}/receipts", async (long id, ReceiptInput body, HttpContext ctx, MoneyService m) =>
            new { id = await m.ReceiveAsync(ctx.Actor(), id, body, ctx.RequestAborted) });
        api.MapPost("/invoices/{id:long}/credit-notes", async (long id, CreditNoteInput body, HttpContext ctx, MoneyService m) =>
            new { id = await m.CreditNoteAsync(ctx.Actor(), id, body, ctx.RequestAborted) });
        api.MapPost("/receipts/{id:long}/deposit", async (long id, DepositBody body, HttpContext ctx, MoneyService m) =>
            { await m.ChequeAsync(ctx.Actor(), id, body.Version, ChequeState.Deposited, ctx.RequestAborted, body.BankAccountId); return Results.Ok(new { ok = true }); });
        api.MapPost("/receipts/{id:long}/bounced", async (long id, VersionBody body, HttpContext ctx, MoneyService m) =>
            { await m.ChequeAsync(ctx.Actor(), id, body.Version, ChequeState.Bounced, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/expenses", async (ExpenseInput body, HttpContext ctx, MoneyService m) =>
            new { id = await m.PayOutAsync(ctx.Actor(), body, ctx.RequestAborted) });
        api.MapGet("/petty-cash", (DateOnly? date, HttpContext ctx, MoneyService m) => m.PettyCashAsync(ctx.Actor(), date, ctx.RequestAborted));
        api.MapPost("/petty-cash/count", (PettyCountInput body, HttpContext ctx, MoneyService m) => m.CountPettyAsync(ctx.Actor(), body, ctx.RequestAborted));
        // Bank accounts and debit cards
        api.MapGet("/banks", (HttpContext ctx, BankService b) => b.GetAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/banks", async (BankAccountInput body, HttpContext ctx, BankService b) => new { (await b.SaveAccountAsync(ctx.Actor(), null, body, ctx.RequestAborted)).Id });
        api.MapPut("/banks/{id:long}", async (long id, BankAccountInput body, HttpContext ctx, BankService b) => new { (await b.SaveAccountAsync(ctx.Actor(), id, body, ctx.RequestAborted)).Id });
        api.MapPost("/cards", async (CardInput body, HttpContext ctx, BankService b) => new { (await b.SaveCardAsync(ctx.Actor(), null, body, ctx.RequestAborted)).Id });
        api.MapPut("/cards/{id:long}", async (long id, CardInput body, HttpContext ctx, BankService b) => new { (await b.SaveCardAsync(ctx.Actor(), id, body, ctx.RequestAborted)).Id });
        // Cheques written to shops
        api.MapGet("/cheques-written", (bool? open, HttpContext ctx, PurchasingService p) => p.ChequesWrittenAsync(ctx.Actor(), open ?? true, ctx.RequestAborted));
        api.MapPost("/cheques-written/{id:long}/cleared", async (long id, DateBody body, HttpContext ctx, PurchasingService p) =>
            { await p.SupplierChequeAsync(ctx.Actor(), id, SupplierChequeState.Cleared, body.Date, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/cheques-written/{id:long}/cancelled", async (long id, DateBody body, HttpContext ctx, PurchasingService p) =>
            { await p.SupplierChequeAsync(ctx.Actor(), id, SupplierChequeState.Cancelled, body.Date, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/cash-moves", async (CashMoveInput body, HttpContext ctx, MoneyService m) =>
            new { id = await m.CashMoveAsync(ctx.Actor(), body, ctx.RequestAborted) });
        api.MapGet("/expenses", (string? range, HttpContext ctx, ReportsService r) => r.ExpensesAsync(ctx.Actor(), range, ctx.RequestAborted));
        api.MapGet("/finance", (DateOnly? from, DateOnly? to, HttpContext ctx, FinanceService f) => f.GetAsync(ctx.Actor(), from, to, ctx.RequestAborted));
        api.MapGet("/finance/jobs/{id:long}", (long id, HttpContext ctx, JobFinanceService f) => f.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapGet("/finance/job-details.xlsx", async (DateOnly from, DateOnly to, HttpContext ctx, JobDetailsExport x) =>
        {
            var bytes = await x.BuildAsync(ctx.Actor(), from, to, ctx.RequestAborted);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"job-details-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.xlsx");
        });
        api.MapGet("/outstanding", (HttpContext ctx, ReportsService r) => r.OutstandingAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/outstanding/detail", (HttpContext ctx, OutstandingService o) => o.GetAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapGet("/cash-flow", (string? range, HttpContext ctx, ReportsService r) => r.CashFlowAsync(ctx.Actor(), range, ctx.RequestAborted));
        api.MapGet("/profit", async (string? month, HttpContext ctx, ReportsService r) =>
            Map.Profit(await r.ProfitAsync(ctx.Actor(), DateOnly.TryParse(month + "-01", out var d) ? d : null, ctx.RequestAborted)));
        api.MapGet("/worker-pay", (string? month, HttpContext ctx, Velkora.Workshop.Core.Data.WorkshopDb db, IClock clock) =>
            WorkerPay.MonthAsync(db, clock, ctx.Actor(), DateOnly.TryParse(month + "-01", out var d) ? d : null, ctx.RequestAborted));
        api.MapGet("/money-kpis", async (DateOnly? from, DateOnly? to, HttpContext ctx, ReportsService r) =>
        {
            var a = ctx.Actor();
            if (!Velkora.Workshop.Core.Rules.Permissions.Has(a, Velkora.Workshop.Core.Rules.Permission.MoneyView)) return Results.Ok((object?)null);
            return Results.Ok(await r.KpisAsync(ctx.RequestAborted, from, to));
        });

        // Work orders and staff
        api.MapGet("/jobs/{id:long}/work-order", (long id, HttpContext ctx, WorkOrderService w) => w.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPut("/jobs/{id:long}/work-order/sections", async (long id, SectionsBody body, HttpContext ctx, WorkOrderService w) =>
        {
            await w.SetSectionsAsync(ctx.Actor(), id, body.Sections, ctx.RequestAborted);
            return await w.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapPut("/work-sections/{id:long}", async (long id, UpdateSectionRequest body, HttpContext ctx, WorkOrderService w) =>
        {
            var jobId = await w.UpdateSectionAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await w.GetAsync(ctx.Actor(), jobId, ctx.RequestAborted);
        });
        api.MapPut("/jobs/{id:long}/paint-panels", async (long id, SavePaintRequest body, HttpContext ctx, WorkOrderService w) =>
        {
            await w.SavePaintAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return await w.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        });
        api.MapGet("/employees", async (HttpContext ctx, WorkOrderService w) =>
            (await w.EmployeesAsync(ctx.Actor(), ctx.RequestAborted)).Select(e => new EmployeeDto(e.Id, e.Name, e.Trade, e.Phone, e.IsActive)));
        api.MapPost("/employees", async (EmployeeInput body, HttpContext ctx, WorkOrderService w) =>
        {
            var e = await w.SaveEmployeeAsync(ctx.Actor(), null, body, ctx.RequestAborted);
            return new EmployeeDto(e.Id, e.Name, e.Trade, e.Phone, e.IsActive);
        });
        api.MapPut("/employees/{id:long}", async (long id, EmployeeInput body, HttpContext ctx, WorkOrderService w) =>
        {
            var e = await w.SaveEmployeeAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return new EmployeeDto(e.Id, e.Name, e.Trade, e.Phone, e.IsActive);
        });
        api.MapGet("/settings/panel-rates", async (HttpContext ctx, WorkOrderService w) =>
        {
            // Every panel type is listed, with 0 where no rate has been set yet.
            var saved = (await w.PanelRatesAsync(ctx.Actor(), ctx.RequestAborted)).ToDictionary(r => r.PanelType);
            return PanelIds.Types.Select(t => new PanelRateDto(t, PanelIds.TypeName(t),
                saved.GetValueOrDefault(t)?.PaintRate ?? 0, saved.GetValueOrDefault(t)?.TouchUpRate ?? 0)).ToList();
        });
        api.MapPut("/settings/panel-rates", async (List<PanelRateDto> body, HttpContext ctx, WorkOrderService w) =>
        {
            await w.SavePanelRatesAsync(ctx.Actor(), body.Select(r => new PanelRate { PanelType = r.PanelType, PaintRate = r.PaintRate, TouchUpRate = r.TouchUpRate }).ToList(), ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPut("/settings/logo", async (LogoBody body, HttpContext ctx, WorkOrderService w) =>
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(body.Base64 ?? ""); }
            catch (FormatException) { throw new Velkora.Workshop.Core.Rules.BusinessRuleException("logo", "The file could not be read."); }
            await w.SaveLogoAsync(ctx.Actor(), bytes, ctx.RequestAborted, body.Slot ?? WorkOrderService.LogoSlot);
            return Results.Ok(new { ok = true });
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4 * 1024 * 1024));

        // Job documents and the vehicle check-in
        api.MapGet("/employees/{id:long}/advance", async (long id, HttpContext ctx, Velkora.Workshop.Core.Data.WorkshopDb db) =>
        {
            Velkora.Workshop.Core.Rules.Permissions.Require(ctx.Actor(), Velkora.Workshop.Core.Rules.Permission.ExpensesRecord);
            return new { open = await WorkerAdvances.OpenAsync(db, id, ctx.RequestAborted) };
        });
        // Salvage reports: parts handed back to the insurer, printed on the letterhead, signed and scanned back in.
        api.MapGet("/jobs/{id:long}/salvage-reports", (long id, HttpContext ctx, SalvageReportService s) => s.GetAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/salvage-reports", (long id, MakeSalvageReport body, HttpContext ctx, SalvageReportService s) => s.MakeAsync(ctx.Actor(), id, body, ctx.RequestAborted));
        api.MapGet("/salvage-reports/{id:long}", (long id, HttpContext ctx, SalvageReportService s) => s.PrintAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/salvage-reports/{id:long}/signed", async (long id, SignSalvageReport body, HttpContext ctx, SalvageReportService s) =>
            { await s.SignAsync(ctx.Actor(), id, body, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapPost("/salvage-reports/{id:long}/cancel", async (long id, HttpContext ctx, SalvageReportService s) =>
            { await s.CancelAsync(ctx.Actor(), id, ctx.RequestAborted); return Results.Ok(new { ok = true }); });
        api.MapGet("/jobs/{id:long}/documents", (long id, HttpContext ctx, DocumentService d) => d.ListAsync(ctx.Actor(), id, ctx.RequestAborted));
        api.MapPost("/jobs/{id:long}/documents", async (long id, HttpContext ctx, DocumentService d) =>
        {
            if (!ctx.Request.HasFormContentType) return Results.Json(Errors.Body("bad_request", "file", "Send the file as a form upload."), statusCode: 400);
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var file = form.Files.GetFile("file");
            if (file is null) return Results.Json(Errors.Body("rule", "file", "Choose a file."), statusCode: 400);
            if (!int.TryParse(form["documentTypeId"], out var typeId)) return Results.Json(Errors.Body("rule", "documentTypeId", "Choose what kind of document this is."), statusCode: 400);
            await using var stream = file.OpenReadStream();
            long? revisionId = long.TryParse(form["revisionId"], out var rv) ? rv : null;
            long? replacesId = long.TryParse(form["replacesId"], out var rp) ? rp : null;
            var doc = await d.UploadAsync(ctx.Actor(), id, typeId, file.FileName, form["note"], stream, ctx.RequestAborted, revisionId, replacesId);
            return Results.Ok(new { doc.Id });
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(16 * 1024 * 1024));
        api.MapGet("/documents/{id:long}/file", async (long id, HttpContext ctx, DocumentService d) =>
        {
            var (doc, stream) = await d.OpenAsync(ctx.Actor(), id, ctx.RequestAborted);
            ctx.Response.Headers.CacheControl = "private, no-store";
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; sandbox";
            return Results.File(stream, doc.ContentType, doc.FileName, enableRangeProcessing: true);
        });
        api.MapPost("/documents/{id:long}/delete", async (long id, ReasonBody body, HttpContext ctx, DocumentService d) =>
        {
            await d.DeleteAsync(ctx.Actor(), id, body.Reason, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapGet("/settings/document-types", (DocumentService d, HttpContext ctx) => d.TypesAsync(ctx.RequestAborted));
        api.MapPost("/settings/document-types", async (DocumentTypeInput body, HttpContext ctx, DocumentService d) =>
        {
            await d.SaveTypeAsync(ctx.Actor(), body, ctx.RequestAborted);
            return await d.TypesAsync(ctx.RequestAborted);
        });
        api.MapGet("/settings/inventory-items", (DocumentService d, HttpContext ctx) => d.InventoryItemsAsync(ctx.RequestAborted));
        api.MapPut("/settings/inventory-items", async (NamesBody body, HttpContext ctx, DocumentService d) =>
        {
            await d.SaveInventoryItemsAsync(ctx.Actor(), body.Names, ctx.RequestAborted);
            return await d.InventoryItemsAsync(ctx.RequestAborted);
        });
        api.MapGet("/jobs/{id:long}/inventory", async (long id, HttpContext ctx, DocumentService d) =>
            await d.InventoryAsync(ctx.Actor(), id, ctx.RequestAborted) is { } v
                ? Results.Ok(new InventoryDto(v.Id, v.Version, v.FuelLevel, v.Mileage, v.Remarks, v.CheckedAt,
                    v.Lines.OrderBy(l => l.Id).Select(l => new InventoryLineInput(l.ItemName, l.State, l.Quantity, l.Note)).ToList()))
                : Results.Ok((object?)null));
        api.MapPut("/jobs/{id:long}/inventory", async (long id, SaveInventoryRequest body, HttpContext ctx, DocumentService d) =>
        {
            await d.SaveInventoryAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        // Office PC copy: devices are managed by the owner; the agent uses its own key, not a session.
        api.MapGet("/backup/status", (BackupService b, HttpContext ctx) => b.StatusAsync(ctx.RequestAborted));
        api.MapGet("/settings/backup-devices", (BackupService b, HttpContext ctx) => b.DevicesAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/settings/backup-devices", async (NameBody body, HttpContext ctx, BackupService b) =>
        {
            var (d, key) = await b.CreateDeviceAsync(ctx.Actor(), body.Name, ctx.RequestAborted);
            return Results.Ok(new { d.Id, d.Name, key });
        });
        api.MapPost("/settings/backup-devices/{id:long}/revoke", async (long id, HttpContext ctx, BackupService b) =>
        {
            await b.RevokeDeviceAsync(ctx.Actor(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        var agent = app.MapGroup("/api/backup-agent").AddEndpointFilter(async (fc, next) =>
        {
            var header = fc.HttpContext.Request.Headers.Authorization.ToString();
            var key = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            var device = await fc.HttpContext.RequestServices.GetRequiredService<BackupService>().AuthenticateAsync(key, fc.HttpContext.RequestAborted);
            if (device is null) return Results.Json(Errors.Body("device", null, "This PC key is not valid or was switched off."), statusCode: 401);
            fc.HttpContext.Items["velkora.device"] = device;
            return await next(fc);
        });
        agent.MapGet("/pending", (int? limit, BackupService b, HttpContext ctx) =>
            b.PendingAsync((Velkora.Workshop.Core.Domain.BackupDevice)ctx.Items["velkora.device"]!, limit ?? 50, ctx.RequestAborted));
        agent.MapGet("/files/{id:long}", async (long id, BackupService b, HttpContext ctx) =>
            Results.File(await b.OpenAsync((Velkora.Workshop.Core.Domain.BackupDevice)ctx.Items["velkora.device"]!, id, ctx.RequestAborted), "application/octet-stream"));
        agent.MapPost("/confirm", async (ConfirmBody body, BackupService b, HttpContext ctx) =>
        {
            await b.ConfirmAsync((Velkora.Workshop.Core.Domain.BackupDevice)ctx.Items["velkora.device"]!, body.Id, body.Sha256, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        // Users and settings
        api.MapGet("/users", async (HttpContext ctx, MasterService m) =>
            (await m.UsersAsync(ctx.Actor(), ctx.RequestAborted)).Select(u => new UserDto(u.Id, u.Username, u.DisplayName, u.Role, u.IsActive, u.EmployeeId, u.Added, u.Removed, u.Effective, u.IsSupport)));
        api.MapGet("/users/roles", (HttpContext ctx, MasterService m) => m.RoleDefaults(ctx.Actor()));
        api.MapPut("/users/{id:long}/access", async (long id, UserAccessInput body, HttpContext ctx, MasterService m) =>
        {
            var u = await m.SetAccessAsync(ctx.Actor(), id, body, ctx.RequestAborted);
            return new UserDto(u.Id, u.Username, u.DisplayName, u.Role, u.IsActive, u.EmployeeId, u.Added, u.Removed, u.Effective, u.IsSupport);
        });
        api.MapPost("/users/{id:long}/password", async (long id, PasswordBody body, HttpContext ctx, MasterService m) =>
        {
            var pass = await m.SetPasswordAsync(ctx.Actor(), id, body.Password, ctx.RequestAborted);
            ctx.Response.Headers.CacheControl = "no-store";
            return new { password = pass };
        });
        api.MapDelete("/users/{id:long}", async (long id, HttpContext ctx, MasterService m) =>
        {
            await m.DeleteUserAsync(ctx.Actor(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/me/password", async (OwnPasswordBody body, HttpContext ctx, AuthService a) =>
        {
            ctx.Request.Cookies.TryGetValue(Http.SessionCookie, out var token);
            await a.ChangeOwnPasswordAsync(ctx.Actor(), body.Current, body.Password, token, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapGet("/people", (HttpContext ctx, MasterService m) => m.PeopleAsync(ctx.Actor(), ctx.RequestAborted));
        api.MapPost("/users/{id:long}/staff", async (long id, StaffLinkBody body, HttpContext ctx, MasterService m) =>
        {
            await m.LinkStaffAsync(ctx.Actor(), id, body.EmployeeId, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapPost("/users", async (CreateUserRequest body, HttpContext ctx, MasterService m) =>
        {
            var u = await m.CreateUserAsync(ctx.Actor(), body, ctx.RequestAborted);
            return new UserDto(u.Id, u.Username, u.DisplayName, u.Role, u.IsActive, u.EmployeeId);
        });
        api.MapPost("/users/{id:long}/active", async (long id, ActiveBody body, HttpContext ctx, MasterService m) =>
        {
            await m.SetUserActiveAsync(ctx.Actor(), id, body.Active, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
        api.MapGet("/settings/profile", async (HttpContext ctx, MasterService m) => Map.Profile(await m.ProfileAsync(ctx.RequestAborted), await m.NextJobNoAsync(ctx.RequestAborted), await m.NextQuoteNoAsync(ctx.RequestAborted)));
        api.MapPut("/settings/profile", async (ProfileInput body, HttpContext ctx, MasterService m) =>
            Map.Profile(await m.SaveProfileAsync(ctx.Actor(), body, ctx.RequestAborted), await m.NextJobNoAsync(ctx.RequestAborted), await m.NextQuoteNoAsync(ctx.RequestAborted)));
    }

    private static async Task<EstimateDto> EstimateDto(EstimateService s, HttpContext ctx, long id)
    {
        var view = await s.GetAsync(ctx.Actor(), id, ctx.RequestAborted);
        return Map.Estimate(view, await s.DefaultCustomerPercentAsync(ctx.RequestAborted));
    }
}

public static class AppInfo
{
    public static string Version => typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}
