namespace StudiaAI.Bypass.Services;

using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StudiaAI.Bypass.Models;
using StudiaAI.Storage;
using StudiaAI.Core;

public sealed class QuestionExtractor : BackgroundService
{
    private readonly XueTongBypassService _bypass;
    private readonly ILogger<QuestionExtractor> _logger;
    private readonly AnalysisService _analysisService;
    private readonly ConcurrentQueue<QuestionPayload> _queue = new();

    public QuestionExtractor(
        XueTongBypassService bypass,
        AnalysisService analysisService,
        ILogger<QuestionExtractor> logger)
    {
        _bypass = bypass;
        _analysisService = analysisService;
        _logger = logger;

        _bypass.QuestionReceived += OnQuestionReceived;
    }

    private void OnQuestionReceived(object? sender, QuestionPayload payload)
    {
        _queue.Enqueue(payload);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Question extractor started");

        while (!stoppingToken.IsCancellationRequested)
        {
            if (_queue.TryDequeue(out var payload))
            {
                await ProcessQuestionAsync(payload, stoppingToken);
            }
            else
            {
                await Task.Delay(200, stoppingToken);
            }
        }
    }

    private async Task ProcessQuestionAsync(QuestionPayload payload, CancellationToken token)
    {
        try
        {
            var questionText = ExtractQuestionText(payload);
            if (string.IsNullOrWhiteSpace(questionText)) return;

            _logger.LogInformation("Extracted question: {Text}", questionText[..Math.Min(100, questionText.Length)]);

            // 根据题目内容推断类型
            var question = new Question(
                Stem: questionText,
                Options: Array.Empty<QuestionOption>(),
                Type: InferQuestionType(questionText),
                SourceUrl: "xuetong_bypass",
                CaptureMethod: "auto_extract"
            );

            await _analysisService.SubmitAsync(question, false, token);

            _logger.LogInformation("Analysis submitted for question {Id}", question.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process question from bypass");
        }
    }

    private string ExtractQuestionText(QuestionPayload payload)
    {
        return payload.Type switch
        {
            "current_question" => payload.Question.GetProperty("stem").GetString()
                                ?? payload.Question.GetProperty("content").GetString()
                                ?? payload.Question.ToString(),
            "ipc_call" => payload.Result.GetProperty("data").GetProperty("stem").GetString()
                         ?? payload.Result.GetProperty("data").GetProperty("content").GetString()
                         ?? payload.Result.ToString(),
            _ => payload.Data.GetProperty("stem").GetString()
                 ?? payload.Data.GetProperty("content").GetString()
                 ?? payload.Data.ToString()
        };
    }

    private static QuestionType InferQuestionType(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return QuestionType.Unknown;
        var lower = text.ToLower();
        if (lower.Contains("判断") || lower.Contains("true") || lower.Contains("false") || lower.Contains("对错"))
            return QuestionType.TrueFalse;
        if (lower.Contains("填空"))
            return QuestionType.FillBlank;
        if (lower.Contains("多选") || lower.Contains("多项选择"))
            return QuestionType.MultiChoice;
        if (lower.Contains("单选") || lower.Contains("选择题"))
            return QuestionType.SingleChoice;
        return QuestionType.Unknown;
    }
}