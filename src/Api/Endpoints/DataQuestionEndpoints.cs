// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Questions;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Questions Aftory answers from its own records by fixed rules (PSCP-097, docs/75). A read like the lists it draws on,
/// so every member may ask, also with AI off; only the wording by a model goes through the AI gateway.
/// </summary>
internal static class DataQuestionEndpoints
{
    public static IEndpointRouteBuilder MapDataQuestionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/data-questions/{question}", async (string question, Guid? productId, Guid? customerId, Guid? installationId, string? vulnerabilityId,
                Guid? campaignId, string? reportKind, Guid? reportId, DataQuestions questions, CancellationToken ct) =>
            {
                var result = await questions.AnswerAsync(question,
                    new DataQuestionScope(productId, customerId, installationId, vulnerabilityId, campaignId, reportKind, reportId), ct);
                return result switch
                {
                    { Answer: { } answer } => Results.Ok(answer),
                    { NotFound: true } => Problems.NotFound(),
                    { Field: "question" } => Problems.NotFound(),
                    _ => Problems.Validation(result.Field ?? "question", result.Message ?? "Invalid."),
                };
            })
            .WithName("AnswerDataQuestion").WithTags("Questions").RequireTenant(Roles.All).WithinProducts();

        return app;
    }
}
