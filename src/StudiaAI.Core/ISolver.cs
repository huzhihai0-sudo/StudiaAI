using System;
using System.Threading;
using System.Threading.Tasks;
using StudiaAI.Core;

namespace StudiaAI.Core;

/// <summary>
/// 解题器接口：解耦 Storage 与具体实现
/// </summary>
public interface ISolver
{
    Task<AnswerResult> SolveAsync(Question question, CancellationToken ct = default);
    void Dispose();
}
