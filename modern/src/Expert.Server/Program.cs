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
if (string.IsNullOrWhiteSpace(historyConnection))
    builder.Services.AddSingleton<IQuestionRepository, InMemoryQuestionRepository>();
else
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(historyConnection));
    builder.Services.AddSingleton<IQuestionRepository, PostgresQuestionRepository>();
}
builder.Services.AddSingleton<HistoryAnswerService>();
builder.Services.AddProblemDetails();
var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapPost("/api/v1/ask", (CreateQuestion request, HistoryAnswerService history) =>
{
    try
    {
        var result = history.Ask(request.Text);
        var outcome = result.Outcome switch
        {
            AskOutcome.VerifiedHistory => "verified_history",
            AskOutcome.PendingVerification => "pending_verification",
            _ => "pending_human"
        };
        return Results.Ok(new HistoryAnswerDto(result.QuestionId, outcome, result.Answer, result.VerifiedAt));
    }
    catch (ArgumentException) { return Results.BadRequest(new { code = "invalid_text" }); }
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
questions.MapPost("/{id:guid}/review", (Guid id, ReviewDecision request, IQuestionRepository repository) =>
    repository.TryReview(id, request.Revision, request.Approve, DateTimeOffset.UtcNow) switch
    {
        ReviewResult.Applied => Results.NoContent(),
        ReviewResult.Missing => Results.NotFound(),
        ReviewResult.Conflict => Results.Conflict(new { code = "stale_or_missing_candidate" }),
        _ => Results.BadRequest(new { code = "invalid_review" })
    });
app.Run();

static QuestionDto ToDto(Question q) => new(q.Id, q.Text, q.VerifiedAnswer, q.State switch
{
    QuestionState.Verified => "verified",
    QuestionState.PendingVerification => "pending_verification",
    _ => "pending_human"
}, q.VerifiedAt);
