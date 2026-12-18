using Expert.Domain;
using Expert.Server;

var repo = new InMemoryQuestionRepository();
var history = new HistoryAnswerService(repo);
var first = history.Ask("Café");
Check(first.Outcome == AskOutcome.PendingHuman && first.Answer is null, "Unknown -> human");
var duplicate = history.Ask("CAFE\u0301");
Check(duplicate.QuestionId == first.QuestionId && repo.List(0, 10).Count == 1, "Canonical reuse of pending");
Check(repo.TryAnswer(first.QuestionId, " ") == AnswerResult.Invalid, "Invalid answer");
var results = new AnswerResult[20];
Parallel.For(0, results.Length, i => results[i] = repo.TryAnswer(first.QuestionId, "answer " + i));
Check(results.Count(x => x == AnswerResult.Applied) == 1, "Exactly one atomic submission");
Check(results.Count(x => x == AnswerResult.AlreadyAnswered) == 19, "Others conflict");
var candidate = repo.Find(first.QuestionId)!;
Check(candidate.Candidate is not null && candidate.VerifiedAnswer is null, "Candidate private");
var waiting = history.Ask("CAFÉ");
Check(waiting.Outcome == AskOutcome.PendingVerification && waiting.Answer is null, "Never reuse unverified");
Check(repo.TryReview(first.QuestionId, Guid.NewGuid(), true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Reject stale review");
Check(repo.TryReview(first.QuestionId, candidate.AnswerRevision!.Value, false, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Reject");
Check(history.Ask("Café").Outcome == AskOutcome.PendingHuman, "Reopen");
Check(repo.TryAnswer(first.QuestionId, "verified exact answer") == AnswerResult.Applied, "New human answer");
var revision = repo.Find(first.QuestionId)!.AnswerRevision!.Value;
Check(repo.TryReview(first.QuestionId, candidate.AnswerRevision.Value, true, DateTimeOffset.UtcNow) == ReviewResult.Conflict, "Old revision rejected");
Check(repo.TryReview(first.QuestionId, revision, true, DateTimeOffset.UtcNow) == ReviewResult.Applied, "Verified");
var found = history.Ask("café");
Check(found.Outcome == AskOutcome.VerifiedHistory && found.Answer == "verified exact answer" && found.VerifiedAt is not null && found.QuestionId == first.QuestionId, "Only exact verified historical source");
Check(history.Ask("different question").Answer is null, "No invention");
Check(repo.TryAnswer(Guid.NewGuid(), "x") == AnswerResult.Missing, "Missing");
var concurrent = new Guid[40];
Parallel.For(0, concurrent.Length, i => concurrent[i] = history.Ask("new unknown").QuestionId);
Check(concurrent.Distinct().Count() == 1, "One queue item across concurrent asks");
Console.WriteLine("17 history and repository checks passed.");

static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
