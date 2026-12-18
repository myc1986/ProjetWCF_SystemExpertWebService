using Expert.Domain;
using Expert.Server;

var repo = new InMemoryQuestionRepository();
var q = Question.Create("Café");
Check(repo.TryAdd(q), "First create");
Check(!repo.TryAdd(Question.Create("CAFE\u0301")), "Canonical duplicate");
Check(repo.Find(q.Id)?.Answer is null, "Find unanswered");
Check(repo.TryAnswer(q.Id, " ") == AnswerResult.Invalid, "Invalid answer");
var results = new AnswerResult[20];
Parallel.For(0, results.Length, i => results[i] = repo.TryAnswer(q.Id, "answer " + i));
Check(results.Count(x => x == AnswerResult.Applied) == 1, "Exactly one atomic transition");
Check(results.Count(x => x == AnswerResult.AlreadyAnswered) == 19, "Others conflict");
Check(repo.Find(q.Id)?.Answer is not null, "Answer saved");
Check(repo.TryAnswer(Guid.NewGuid(), "x") == AnswerResult.Missing, "Missing");
Check(repo.List(0, 10).Count == 1, "List");
Console.WriteLine("9 repository checks passed.");

static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }
