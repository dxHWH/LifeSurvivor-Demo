using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using GamePlayArchitecture.Combat.Editor;
using LifeSurvivor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>在复制的正式 Survival 场景中使用原生 PlayerLoop 验证接线、接触、暂停和重开。</summary>
[InitializeOnLoad]
public static class LifeCombatRegression
{
    private static readonly List<string> Results = new List<string>();
    private static ATopDownGameMode mode;
    private static AEnemySpawner spawner;
    private static CombatantBehaviour player;
    private static AEnemyPawn enemy;
    private static CombatTarget oldTarget;
    private static TimerScope oldTimers;
    private static double started;
    private static double phaseStarted;
    private static double combatTime;
    private static Vector3 enemyPosition;
    private static int phase;
    private static int deaths;
    private static int failures;
    private static bool sawProjectile;
    private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    static LifeCombatRegression()
    {
        EditorApplication.playModeStateChanged += state =>
{
    if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("LifeCombatPending", false))
    {
        return;
    }

    SessionState.EraseBool("LifeCombatPending");
    started = phaseStarted = EditorApplication.timeSinceStartup;
    Application.logMessageReceived += Log;
    EditorApplication.update += Poll;
};
    }

    public static void RunPlayMode()
    {
        // 只在隔离工程中预检整组项目表；保留正式场景当前 SO 内容，不用夹具覆盖项目调参。
        CombatCsvImporter.Prepare("Assets/CombatConfig/Tables", "Assets/CombatConfig/Definitions", "Assets/CombatConfig/CombatCatalog.asset");
        SessionState.SetBool("LifeGasCsvValidated", true);
        EditorSceneManager.OpenScene("Assets/Scenes/Survival.unity");
        SessionState.SetBool("LifeCombatPending", true);
        EditorApplication.EnterPlaymode();
    }

    private static void Log(string message, string trace, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception)
        {
            ++failures;
            Results.Add("UNITY_ERROR " + message);
        }
    }

    private static void Check(bool ok, string name)
    {
        if (!ok)
        {
            ++failures;
        }

        Results.Add((ok ? "PASS " : "FAIL ") + name);
        Debug.Log("[LifeCombat] " + Results[Results.Count - 1]);
    }

    private static void Next()
    {
        ++phase;
        phaseStarted = EditorApplication.timeSinceStartup;
    }

    private static AEnemyPawn SpawnNear(float x)
    {
        var known = new HashSet<AEnemyPawn>(Object.FindObjectsOfType<AEnemyPawn>());
        typeof(AEnemySpawner).GetMethod("SpawnEnemy", PrivateInstance).Invoke(spawner, new object[]
        {
            spawner.Waves.Settings.NormalCharacter
        });
        var result = Object.FindObjectsOfType<AEnemyPawn>().Single(p => !known.Contains(p));
        result.SetSpawnPosition(player.transform.position + Vector3.right * x);
        return result;
    }

    private static void Poll()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - started > 45)
            {
                throw new TimeoutException("Life combat phase " + phase);
            }

            switch (phase)
            {
                case 0:
                    mode = Object.FindObjectOfType<ATopDownGameMode>();
                    if (mode != null && mode.CanStart)
                    {
                        mode.StartRun();
                    }

                    if (mode == null || mode.CombatSession == null || mode.CombatSession.Runtime == null)
                    {
                        return;
                    }

                    player = mode.PlayerPawn.GetComponent<CombatantBehaviour>();
                    if (player.Runtime == null)
                    {
                        return;
                    }

                    spawner = Object.FindObjectOfType<AEnemySpawner>();
                    spawner.StopSpawning();
                    foreach (var spawned in Object.FindObjectsOfType<AEnemyPawn>())
                    {
                        spawned.Despawn();
                    }

                    Check(player.Runtime.Health == 100 && player.Weapon != null && mode.PlayerPawn is ASurvivalPlayerPawn, "正式场景玩家满血与开局武器接线");
                    Check(SessionState.GetBool("LifeGasCsvValidated", false) && CombatCsv.FileNames.Count == 23, "23张项目CSV通过新增标签技能及既有波次掉落扩展预检");
                    oldTimers = mode.CombatSession.Runtime.Timers;
                    Check(TimerSystem.Instance.OwnsScope(oldTimers), "正式场景通过自研TimerSystem创建战斗计时域");
                    Check(player.Abilities.Find(player.Weapon.Ability) != null, "正式自动武器注册到角色统一技能入口");
                    Check(Math.Abs(mode.PlayerPawn.Movement.MoveSpeed - 5) < 0.0001 && mode.GameState.MatchState == AGameState.EMatchState.InProgress, "SO驱动玩家速度并正式开局");
                    Check(Object.FindObjectOfType<ACameraFollow2D>() != null && EditorBuildSettings.scenes.Any(x => x.enabled && x.path.EndsWith("Survival.unity")), "保留既有镜头与构建入口");
                    enemy = SpawnNear(2);
                    oldTarget = enemy.GetComponent<CombatantBehaviour>().Target;
                    Check(oldTarget.Entity.Abilities.Granted.Any(x => x.Definition.Id == "skill.contact"), "正式敌人接触技能注册到统一入口");
                    oldTarget.Entity.Died += _ => ++deaths;
                    Next();
                    break;
                case 1:
                    sawProjectile |= mode.CombatSession.ActiveProjectiles > 0;
                    if (deaths == 0 || spawner.EnemyCount != 0)
                    {
                        return;
                    }

                    Check(sawProjectile && deaths == 1 && !oldTarget.IsValid, "原生物理帧自动射击并死亡回收一次");
                    enemy = SpawnNear(2);
                    var current = enemy.GetComponent<CombatantBehaviour>();
                    Check(current.Runtime.Health == 20 && !current.Target.Identity.Equals(oldTarget.Identity), "再次生成敌人重置生命和身份");
                    current.Runtime.Buffs.Apply("demo.slow", player.Runtime.Capture(), new EffectExecution(), "slow");
                    Check(Math.Abs(enemy.Movement.MoveSpeed - 1.4) < 0.0001, "减速Buff实时传入已有移动组件");
                    player.Runtime.Buffs.Apply("buff.contactDamage", current.Runtime.Capture(), new EffectExecution(), "hurt");
                    Check(player.Runtime.Health == 90, "敌人伤害Buff与玩家受伤无敌接入");
                    mode.SetPaused("upgrade", true);
                    mode.SetPaused("observatory", true);
                    combatTime = mode.CombatSession.Runtime.Time;
                    enemyPosition = enemy.transform.position;
                    Check(mode.Growth.CompleteChoice(1, "growth.damage") && !mode.Growth.CompleteChoice(1, "growth.damage") && mode.Growth.GetLevel("growth.damage") == 1 && player.Runtime.Health == 100, "暂停升级更新成长并每级只治疗一次");
                    Check(mode.Growth.CompleteChoice(2, "growth.multishot") && mode.Growth.CompleteChoice(3, "growth.multishot") && mode.Growth.CompleteChoice(4, "growth.multishot") && !mode.Growth.AvailableUpgrades().Any(x => x.Data.Id == "growth.multishot"), "连续升级不恢复战斗且满级退出候选");
                    Check(Math.Abs(player.Runtime.Stats.Get(StatRole.Attack, player.Weapon.Instance) - 12) < 0.0001, "局内伤害成长作用于选定武器");
                    Next();
                    break;
                case 2:
                    if (EditorApplication.timeSinceStartup - phaseStarted < 0.7)
                    {
                        return;
                    }

                    Check(Time.timeScale == 0 && mode.CombatSession.Runtime.Time == combatTime && enemy.transform.position == enemyPosition, "真实等待期间暂停攻击Buff与刚体运动");
                    mode.SetPaused("observatory", false);
                    Check(Time.timeScale == 0 && !mode.CombatSession.CanFight, "关闭观察台保留升级暂停");
                    player.Weapon.Dispose(); // 接触测试停止射击，保留原生碰撞/AI/伤害路径。
                    mode.SetPaused("upgrade", false);
                    Check(Time.timeScale > 0 && mode.CombatSession.CanFight, "全部选择后恢复之前的时间倍率");
                    Next();
                    break;
                case 3:
                    if (EditorApplication.timeSinceStartup - phaseStarted < 0.6)
                    {
                        return;
                    }

                    enemy.SetSpawnPosition(player.transform.position);
                    SpawnNear(0);
                    combatTime = mode.CombatSession.Runtime.Time;
                    Next();
                    break;
                case 4:
                    if (player.Runtime.Health == 100)
                    {
                        return;
                    }

                    Check(player.Runtime.Health == 90 && player.Runtime.Buffs.IsInvulnerable, "两个真实敌人同时接触只扣一次并共享无敌");
                    foreach (var contact in Object.FindObjectsOfType<EnemyContactAttack>())
                    {
                        // 停用组件由所属 Actor 收尾，保留敌人的战斗出生供下一步伤害检查使用。
                        contact.enabled = false;
                    }

                    Next();
                    break;
                case 5:
                    if (EditorApplication.timeSinceStartup - phaseStarted < 0.6)
                    {
                        return;
                    }

                    var source = enemy.GetComponent<CombatantBehaviour>().Runtime;
                    player.Runtime.Buffs.Apply("buff.contactDamage", new AttackSnapshot(source.Identity, source.Faction, 100000, 0, 1), new EffectExecution(), "fatal");
                    Check(mode.GameState.MatchState == AGameState.EMatchState.WaitingPostMatch && mode.CombatSession.Runtime.Ended && !mode.PlayerPawn.CanMove && !spawner.IsSpawning, "玩家死亡停止全局战斗刷怪与移动");
                    Check(oldTimers.IsDisposed && oldTimers.Count == 0 && !TimerSystem.Instance.OwnsScope(oldTimers), "终局取消旧计时器并向宿主注销");
                    SceneManager.LoadScene("Assets/Scenes/Survival.unity");
                    Next();
                    break;
                case 6:
                    mode = Object.FindObjectOfType<ATopDownGameMode>();
                    if (mode != null && mode.CanStart)
                    {
                        mode.StartRun();
                    }

                    if (mode == null || mode.CombatSession == null || mode.CombatSession.Runtime == null)
                    {
                        return;
                    }

                    player = mode.PlayerPawn.GetComponent<CombatantBehaviour>();
                    if (player.Runtime == null)
                    {
                        return;
                    }

                    Check(player.Runtime.Health == 100 && player.Runtime.Buffs.Count == 0 && mode.Growth.RunLevels.Count == 0 && player.Weapon.Ready, "重开正式场景清除上局生命Buff成长与冷却");
                    Check(mode.CombatSession.Runtime.Timers != oldTimers && TimerSystem.Instance.OwnsScope(mode.CombatSession.Runtime.Timers), "重开创建新计时域且旧域不复活");
                    GasIntegrationChecks();
                    Finish();
                    break;
            }
        }
        catch (Exception error)
        {
            ++failures;
            Results.Add("HARNESS_EXCEPTION " + error);
            Finish();
        }
    }

    private static void GasIntegrationChecks()
    {
        spawner = mode.Enemies;
        spawner.StopSpawning();
        player.Weapon.Dispose();
        var target = SpawnNear(4);
        var runtime = target.Combat.Runtime;
        var handle = player.Abilities.Grant("demo.event");
        var run = mode.CombatSession.TryActivate(player, handle, runtime.Target).Execution;
        player.Runtime.Buffs.Apply("demo.stun", runtime.Capture(), new EffectExecution(), "integration.stun");
        Check(run.Phase == AbilityPhase.Cancelled && run.TaskCount == 0 && player.Runtime.Tags.Has("State.Control"), "正式场景标签Buff取消技能且清理任务");
        var stunned = runtime.Buffs.Apply("demo.stun", player.Runtime.Capture(), new EffectExecution(), "contact.stun");
        var contact = runtime.Abilities.Granted.Single(x => x.Definition.Id == "skill.contact");
        Check(runtime.Abilities.CanActivate(contact.Handle, new AbilityRequest(player.Target, _ => true)) == AbilityFailure.BlockedTags,
            "正式敌人接触入口遵守配置的标签阻止规则");
        runtime.Buffs.Remove(stunned.Handle);
        var roundBuff = runtime.World.Catalog.Get<CharacterDefinition>(target.Combat.CharacterAsset.Data.Id).RoundScalingBuff;
        Check(!string.IsNullOrEmpty(roundBuff) && runtime.Buffs.Count == 1, "波次成长已成为持续Buff并保留来源");
        target.InitializeCombat(mode.CombatSession, round: 2, healthPerRound: 0.5, damagePerRound: 0.2);
        Check(target.Combat.Runtime.Health == 30 && target.Combat.Runtime.Stats.Get(StatRole.Attack) == 12,
            "第二轮参数化Buff按原公式增长并出生满最终生命");
        var boss = mode.CombatSession.Runtime.Catalog.Get<BossDashDefinition>("dash.boss");
        double normal = target.Combat.Runtime.Stats.Get(StatRole.MoveSpeed);
        var speed = target.Combat.Runtime.Buffs.Apply(new BuffSpec(boss.SpeedBuff, target.Combat.Runtime.Capture(), new EffectExecution(), "integration.dash",
            parameters: new Dictionary<string, double>
            {
                ["SpeedDelta"] = boss.Speed - normal
            }));
        Check(target.Combat.Runtime.Stats.Get(StatRole.MoveSpeed) == boss.Speed, "冲刺速度由配置的参数化Buff提供");
        target.Combat.Runtime.Buffs.Remove(speed.Handle);
        Check(target.Combat.Runtime.Stats.Get(StatRole.MoveSpeed) == normal, "冲刺效果撤销恢复原速度");
        mode.EndMatch();
        Check(mode.CombatSession.Runtime.Timers.IsDisposed && !run.IsActive, "正式终局释放所有能力任务与计时域");
    }

    private static void Finish()
    {
        EditorApplication.update -= Poll;
        Application.logMessageReceived -= Log;
        Results.Add("SUMMARY passed=" + Results.Count(x => x.StartsWith("PASS ", StringComparison.Ordinal)) + " failures=" + failures);
        File.WriteAllLines("life-combat-results.txt", Results);
        EditorApplication.Exit(failures == 0 ? 0 : 1);
    }
}
