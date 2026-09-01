using RelationshipCore.Dynamics;
using RelationshipCore.Graphs;
using RelationshipCore.Nodes;
using RelationshipCore.Persistence;
using RelationshipCore.Simulation;

namespace RelationshipCore.Tests.Dynamics;

/// <summary>
/// Раунд правок 2, задача 2: заявленная "утечка" praise между владельцами (Admiration=0.20 у NPC3
/// при отсутствии записи praise₃(action 1)) не воспроизвелась ни через прямой вызов
/// SocialDynamicsEngine.Perceive, ни через живой UI-прогон того же сценария (UI Automation,
/// 2026-07-07) — Appraisal уже хранит praise per-instance (собственный Dictionary&lt;int,float&gt;
/// на каждый NpcState), лишний lookup не найден. Тесты ниже фиксируют это как regression-гарантию
/// ровно по формулировке приёмки задачи 2.
/// </summary>
public class AppraisalTests
{
    [Fact]
    public void GetPraise_NoRecordForAction_ReturnsZero()
    {
        var appraisal = new Appraisal();

        Assert.Equal(0f, appraisal.GetPraise(new ActionId(1)));
    }

    [Fact]
    public void GetPraise_RecordForDifferentAction_DoesNotAffectQueriedAction()
    {
        var appraisal = new Appraisal();
        appraisal.SetPraise(new ActionId(0), 0.00f);

        Assert.Equal(0f, appraisal.GetPraise(new ActionId(1)));
    }

    [Fact]
    public void GetPraise_RecordOnAnotherOwnersAppraisal_DoesNotAffectThisOwner()
    {
        var owner1 = new Appraisal();
        var owner3 = new Appraisal();
        owner1.SetPraise(new ActionId(1), 1.00f);

        Assert.Equal(0f, owner3.GetPraise(new ActionId(1)));
    }

    [Fact]
    public void GetAttitude_RecordOnAnotherOwnersAppraisal_DoesNotAffectThisOwner()
    {
        var owner1 = new Appraisal();
        var owner2 = new Appraisal();
        owner1.SetAttitude(2, 0.20f);

        Assert.Equal(0f, owner2.GetAttitude(2));
    }

    // --- Покрытие RemoveAttitude/RemovePraise (TASK_appraisal_removal_tests.md) ---

    [Fact]
    public void SetAttitudeZero_KeepsKeyInSnapshot_RemoveAttitude_DropsIt()
    {
        // Граница между удалением и обнулением живёт в сериализации: SetAttitude(t, 0)
        // оставляет запись в снапшоте, RemoveAttitude(t) — нет. Тест защищает эту границу:
        // без него вызов удаления можно позже «упростить» до присваивания нуля, и утечка
        // вернётся в другом виде — записью-призраком со значением 0, которую пользователь
        // не создавал и убрать из таблицы не может (TASK_initial_relations_ui.md, шаг 9).
        var appraisal = new Appraisal();
        appraisal.SetAttitude(2, 0f);

        Assert.Contains(2, appraisal.ToAttitudesSnapshot().Keys);

        Assert.True(appraisal.RemoveAttitude(2));
        Assert.DoesNotContain(2, appraisal.ToAttitudesSnapshot().Keys);
    }

    [Fact]
    public void SetPraiseZero_KeepsKeyInSnapshot_RemovePraise_DropsIt()
    {
        // Зеркало границы «удаление ≠ обнуление» для praise, см. комментарий в тесте attitude.
        var appraisal = new Appraisal();
        appraisal.SetPraise(new ActionId(1), 0f);

        Assert.Contains(1, appraisal.ToPraisesSnapshot().Keys);

        Assert.True(appraisal.RemovePraise(new ActionId(1)));
        Assert.DoesNotContain(1, appraisal.ToPraisesSnapshot().Keys);
    }

    [Fact]
    public void RemoveAttitude_MissingOrAlreadyRemovedKey_ReturnsFalse()
    {
        var appraisal = new Appraisal();

        Assert.False(appraisal.RemoveAttitude(2));

        appraisal.SetAttitude(2, 0.5f);
        Assert.True(appraisal.RemoveAttitude(2));
        Assert.False(appraisal.RemoveAttitude(2));
    }

    [Fact]
    public void RemovePraise_MissingOrAlreadyRemovedKey_ReturnsFalse()
    {
        var appraisal = new Appraisal();

        Assert.False(appraisal.RemovePraise(new ActionId(1)));

        appraisal.SetPraise(new ActionId(1), 0.5f);
        Assert.True(appraisal.RemovePraise(new ActionId(1)));
        Assert.False(appraisal.RemovePraise(new ActionId(1)));
    }

    [Fact]
    public void GetAttitude_AfterRemove_ReturnsZero()
    {
        // В вычислениях удалённая запись неотличима от «не задано»: различие живёт только
        // в сериализации, конвейер эмоций его не видит (ADR-011, текущая сила конвенции).
        var appraisal = new Appraisal();
        appraisal.SetAttitude(2, 0.8f);
        appraisal.RemoveAttitude(2);

        Assert.Equal(0f, appraisal.GetAttitude(2));
    }

    [Fact]
    public void GetPraise_AfterRemove_ReturnsZero()
    {
        var appraisal = new Appraisal();
        appraisal.SetPraise(new ActionId(1), 0.8f);
        appraisal.RemovePraise(new ActionId(1));

        Assert.Equal(0f, appraisal.GetPraise(new ActionId(1)));
    }

    [Fact]
    public void SnapshotRoundTrip_RemovedAttitude_DoesNotReappear()
    {
        // Исходный дефект был про сохранённый файл: в нём оказывались лишние записи
        // (Num_8_cl_3.json — praise по действиям 1 и 2 при одной строке в таблице).
        // Поэтому обход идёт через JSON, а не только через Capture/Restore в памяти.
        var graph = new DeepGraph();
        var actions = new ActionDictionary();
        var engine = new SocialDynamicsEngine(graph, actions);
        graph.AddNode(new Node(1));
        var state = engine.RegisterNpc(1, new Personality(0.2f, 0.7f));

        state.Appraisal.SetAttitude(2, 0.6f);
        state.Appraisal.SetAttitude(3, -0.4f);
        state.Appraisal.RemoveAttitude(3);

        var snapshot = SnapshotMapper.Capture(engine);
        var npcSnapshot = Assert.Single(snapshot.Npcs);
        var attitude = Assert.Single(npcSnapshot.Attitudes);
        Assert.Equal(2, attitude.TargetEntityId);

        var restored = SnapshotMapper.Restore(SnapshotJson.Deserialize(SnapshotJson.Serialize(snapshot)));
        var restoredAppraisal = restored.Engine.GetState(1).Appraisal;

        Assert.Equal(0.6f, restoredAppraisal.GetAttitude(2), precision: 5);
        Assert.Equal(0f, restoredAppraisal.GetAttitude(3));
    }

    [Fact]
    public void RemovePraise_ByEqualActionIdWrapper_RemovesRecord()
    {
        // Словарь ключуется по action.Value, а не по экземпляру ActionId: удаление
        // по новой обёртке с тем же номером обязано находить запись. Страховка
        // на случай рефакторинга ключа словаря.
        var appraisal = new Appraisal();
        appraisal.SetPraise(new ActionId(1), 0.5f);

        Assert.True(appraisal.RemovePraise(new ActionId(1)));
        Assert.DoesNotContain(1, appraisal.ToPraisesSnapshot().Keys);
    }
}
