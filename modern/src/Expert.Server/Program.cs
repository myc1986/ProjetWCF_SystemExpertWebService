using Expert.Domain;
using Expert.Sdk;
using Expert.Server;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("This demonstration is not authorized for production.");

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5080);
    options.Limits.MaxRequestBodySize = 32768;
});
var historyConnection = builder.Configuration.GetConnectionString("ExpertHistory");
var aiSettings = builder.Configuration.GetSection("Ai").Get<AiSettings>() ?? new AiSettings();
if (aiSettings.MaximumProcessingMilliseconds is < 100 or > 8000)
    throw new InvalidOperationException("Invalid AI processing deadline.");
if (aiSettings.MonthlyBudgetEur is < 0m or > 1_000_000m)
    throw new InvalidOperationException("Invalid AI monthly budget.");
if (string.IsNullOrWhiteSpace(historyConnection))
{
    if (aiSettings.MonthlyBudgetEur > 0m)
        throw new InvalidOperationException("Positive AI budget requires durable shared storage.");
    builder.Services.AddSingleton<IQuestionRepository, InMemoryQuestionRepository>();
    builder.Services.AddSingleton<IHumanReassessmentRepository, InMemoryHumanReassessmentRepository>();
    builder.Services.AddSingleton<IAiBudgetLedger, InMemoryAiBudgetLedger>();
    builder.Services.AddSingleton<IHumanFallbackQueue, InMemoryHumanFallbackQueue>();
}
else
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(historyConnection));
    builder.Services.AddSingleton<IQuestionRepository, PostgresQuestionRepository>();
    builder.Services.AddSingleton<IHumanReassessmentRepository, PostgresHumanReassessmentRepository>();
    builder.Services.AddSingleton<IAiBudgetLedger, PostgresAiBudgetLedger>();
    builder.Services.AddSingleton<IHumanFallbackQueue, PostgresHumanFallbackQueue>();
}
builder.Services.AddSingleton(aiSettings);
builder.Services.AddHttpClient<IHistoryModelClient, HistoryModelClient>(http =>
{
    http.Timeout = TimeSpan.FromSeconds(10);
    http.MaxResponseContentBufferSize = 65536;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
builder.Services.AddSingleton<HistoryAnswerService>();
builder.Services.AddTransient<BudgetedHistoryService>();
builder.Services.AddProblemDetails();
var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapPost("/api/v1/ask", async (AskQuestion request, BudgetedHistoryService history, CancellationToken ct) =>
{
    try { return Results.Ok(await history.AskAsync(request.Text, request.Locale, ct)); }
    catch (ArgumentException) { return Results.BadRequest(new { code = "invalid_text" }); }
});
// Demo routes: listing and resolving tasks are expert-only in the future authenticated deployment.
app.MapGet("/api/v1/human-fallback", (IHumanFallbackQueue queue, IQuestionRepository repository) =>
{
    var tasks = new List<HumanFallbackTaskDto>();
    foreach (var item in queue.Pending(100))
    {
        var q = repository.Find(item.QuestionId);
        if (q?.State == QuestionState.Verified)
            tasks.Add(new HumanFallbackTaskDto(item.Id, q.Id, q.Text, item.Reason, q.VerifiedAnswer!, q.AnswerRevision!.Value, q.VerifiedAt!.Value));
    }
    return Results.Ok(tasks);
});
app.MapGet("/api/v1/human-fallback/{id:guid}", (Guid id, IHumanFallbackQueue queue, IQuestionRepository repository) =>
{
    var task = queue.Find(id);
    if (task is null) return Results.NotFound();
    var q = repository.Find(task.QuestionId);
    if (task.ResolvedAt is not null && q?.State == QuestionState.Verified && task.VerifiedRevision == q.AnswerRevision)
        return Results.Ok(new HumanFallbackStatusDto(id, q.Id, "resolved_human", q.VerifiedAnswer, q.VerifiedAt, task.ResolvedAt));
    return Results.Ok(new HumanFallbackStatusDto(id, task.QuestionId, "pending_human", null, null, null));
});
app.MapPost("/api/v1/human-fallback/{id:guid}/resolve", (Guid id, ResolveHumanFallback request, IHumanFallbackQueue queue, IQuestionRepository repository) =>
{
    var task = queue.Find(id);
    if (task is null) return Results.NotFound();
    var q = repository.Find(task.QuestionId);
    if (q?.State != QuestionState.Verified || q.AnswerRevision != request.Revision)
        return Results.Conflict(new { code = "source_unavailable" });
    return queue.TryResolve(id, request.Revision, DateTimeOffset.UtcNow) ? Results.NoContent() : Results.Conflict();
});
// Local demonstration only: authenticate request owners, experts and reviewers before production.
var reassess = app.MapGroup("/api/v1/human-reassessment");
reassess.MapPost("/", (RequestHumanReassessment request, IQuestionRepository questions, IHumanReassessmentRepository reviews) =>
{
    var source = questions.Find(request.QuestionId);
    if (source is null) return Results.NotFound();
    if (source.State != QuestionState.Verified || source.AnswerRevision != request.SourceRevision)
        return Results.Conflict(new { code = "source_unavailable" });
    return Results.Ok(ReassessmentStatus(reviews.Create(source.Id, request.SourceRevision, source.Text)));
});
reassess.MapGet("/", (IHumanReassessmentRepository reviews) => Results.Ok(reviews.Pending(100).Select(x =>
    new HumanReassessmentTaskDto(x.Request.Id, x.SourceId, x.Request.Text,
        x.Request.State == QuestionState.PendingVerification ? "pending_verification" : "pending_human",
        x.Request.Candidate, x.Request.AnswerRevision))));
reassess.MapGet("/{id:guid}", (Guid id, IHumanReassessmentRepository reviews) =>
    reviews.Find(id) is { } item ? Results.Ok(ReassessmentStatus(item)) : Results.NotFound());
reassess.MapPost("/{id:guid}/answer", (Guid id, AddAnswer request, IHumanReassessmentRepository reviews) =>
    reviews.TryAnswer(id, request.Text) switch
    {
        AnswerResult.Applied => Results.NoContent(), AnswerResult.Missing => Results.NotFound(),
        AnswerResult.AlreadyAnswered => Results.Conflict(), _ => Results.BadRequest()
    });
reassess.MapPost("/{id:guid}/review", (Guid id, ReviewDecision request, IHumanReassessmentRepository reviews) =>
    reviews.TryReview(id, request.Revision, request.Approve, DateTimeOffset.UtcNow) switch
    {
        ReviewResult.Applied => Results.NoContent(), ReviewResult.Missing => Results.NotFound(),
        ReviewResult.Conflict => Results.Conflict(), _ => Results.BadRequest()
    });
var questions = app.MapGroup("/api/v1/questions");
questions.MapGet("/", (IQuestionRepository repository, int? offset, int? limit) =>
{
    var o = offset ?? 0;
    var l = limit ?? 50;
    if (o < 0 || l is < 1 or > 100) return Results.BadRequest(new { code = "invalid_page" });
    return Results.Ok(repository.List(o, l).Select(ToDto));
});
questions.MapGet("/{id:guid}", (Guid id, IQuestionRepository repository) =>
{
    var q = repository.Find(id);
    return q is null ? Results.NotFound() : Results.Ok(ToDto(q));
});
questions.MapPost("/", (CreateQuestion request, IQuestionRepository repository) =>
{
    Question q;
    try { q = Question.Create(request.Text); }
    catch (ArgumentException) { return Results.BadRequest(new { code = "invalid_text" }); }
    return repository.TryAdd(q)
        ? Results.Created($"/api/v1/questions/{q.Id:D}", ToDto(q))
        : Results.Conflict(new { code = "duplicate_question" });
});
questions.MapPost("/{id:guid}/answer", (Guid id, AddAnswer request, IQuestionRepository repository) =>
    repository.TryAnswer(id, request.Text) switch
    {
        AnswerResult.Applied => Results.NoContent(),
        AnswerResult.Missing => Results.NotFound(),
        AnswerResult.AlreadyAnswered => Results.Conflict(new { code = "question_not_pending_human" }),
        _ => Results.BadRequest(new { code = "invalid_text" })
    });
// Local demo only. In production these two routes require authenticated reviewer authorization.
questions.MapGet("/{id:guid}/review", (Guid id, IQuestionRepository repository) =>
{
    var q = repository.Find(id);
    return q?.State == QuestionState.PendingVerification
        ? Results.Ok(new ReviewCandidateDto(q.Id, q.Text, q.Candidate!, q.AnswerRevision!.Value))
        : Results.NotFound();
});
questions.MapPost("/{id:guid}/review", (Guid id, ReviewDecision request, IQuestionRepository repository, IHumanFallbackQueue queue) =>
{
    var now = DateTimeOffset.UtcNow;
    var result = repository.TryReview(id, request.Revision, request.Approve, now);
    if (result == ReviewResult.Applied && request.Approve)
        queue.TryResolveOriginalQuestion(id, request.Revision, now);
    return result switch
    {
        ReviewResult.Applied => Results.NoContent(),
        ReviewResult.Missing => Results.NotFound(),
        ReviewResult.Conflict => Results.Conflict(new { code = "stale_or_missing_candidate" }),
        _ => Results.BadRequest(new { code = "invalid_review" })
    };
});
app.Run();

static QuestionDto ToDto(Question q) => new(q.Id, q.Text, q.VerifiedAnswer, q.State switch
{
    QuestionState.Verified => "verified",
    QuestionState.PendingVerification => "pending_verification",
    _ => "pending_human"
}, q.VerifiedAt);

static HumanReassessmentDto ReassessmentStatus(HumanReassessment item) => new(item.Request.Id, item.SourceId, item.Request.Text,
    item.Request.State switch { QuestionState.Verified => "resolved_human", QuestionState.PendingVerification => "pending_verification", _ => "pending_human" },
    item.Request.VerifiedAnswer, item.Request.VerifiedAt, item.Request.State == QuestionState.Verified ? "verified_human" : null);
