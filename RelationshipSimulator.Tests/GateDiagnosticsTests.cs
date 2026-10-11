using RelationshipCore.Dynamics;

namespace RelationshipSimulator.Tests;

/// <summary>
/// Диагностика гейта возникновения в пояснениях прогона (ADR-013, п. 8 — условие владельца
/// к асимметричному гейту): подпороговое воздействие видно с числами — потенциал, порог,
/// сдвиг отношения.
/// </summary>
public class GateDiagnosticsTests
{
    [Fact]
    public void RunScenario_SubThresholdEvent_DiagnosticsShowPotentialThresholdAndRelationShift()
    {
        // Потенциал Distress = avg(|effect|, |attitude|) × certainty = 0.16 < порога 0.2.
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -0.16f) },
            new[] { new AttitudeConfig(1, 1, 0.16f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        // Строка с числами примера из ADR-013: потенциал 0.16, порог 0.2, dominance сдвинут на 0.048.
        var line = Assert.Single(result.Diagnostics, d => d.Contains("не превысил порог"));
        Assert.Contains("Distress", line);
        Assert.Contains("0.16", line);
        Assert.Contains("0.20", line);
        Assert.Contains("dominance -0.048", line);
    }

    [Fact]
    public void RunScenario_AboveThresholdEvent_NoGateDiagnostics()
    {
        var session = new SimulationSession();
        session.ResetPreservingConfig(
            new[] { new NpcConfig(1, 0f, 0f), new NpcConfig(2, 0f, 0f) },
            new[] { new ActionConfig(1, -0.9f) },
            new[] { new AttitudeConfig(1, 1, 0.9f) },
            Array.Empty<PraiseConfig>(),
            Array.Empty<InitialRelationConfig>());

        var result = session.RunScenario(new[]
        {
            new EventRow { PerceiverId = 1, AgentId = 2, ActionId = 1, PatientId = 1, Status = EventStatus.Occurred, Time = 0f },
        }, reset: false);

        Assert.True(result.Success);
        Assert.DoesNotContain(result.Diagnostics, d => d.Contains("не превысил порог"));
    }
}
