using Expert.Domain;
using Expert.Sdk;
using Expert.Server;

var builder = WebApplication.CreateBuilder(args);
if (!builder.Environment.IsDevelopment())
    throw new InvalidOperationException("The in-memory demonstration is not authorized for production.");

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5080);
    options.Limits.MaxRequestBodySize = 32768;
});
builder.Services.AddSingleton<IQuestionRepository, InMemoryQuestionRepository>();
builder.Services.AddProblemDetails();
var app = builder.Build();
app.UseExceptionHandler();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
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
        AnswerResult.AlreadyAnswered => Results.Conflict(new { code = "question_already_answered" }),
        _ => Results.BadRequest(new { code = "invalid_text" })
    });
app.Run();

static QuestionDto ToDto(Question q) => new(q.Id, q.Text, q.Answer);
