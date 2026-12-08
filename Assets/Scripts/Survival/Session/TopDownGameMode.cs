using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    public enum SurvivalPhase { MainMenu, Playing, Settlement }

    /// <summary>M7 的唯一结算适配口。接收已冻结、带会话 ID 的结果，由持久化层保证跨重试幂等。</summary>
    public interface IRunSettlementSink { long Settle(RunProgress result); }

    /// <summary>
    /// 正式单场景入口：框架初始化后先显示主菜单；开始按钮才创建本局战斗域、成长、计数与池。
    /// 统一处理暂停、正常死亡和主动结束；重新开局重建出生身份与计时域，不使用临时钱包。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TopDownGameMode : AGameMode
    {
        [SerializeField] private APawn playerPawn;
        [SerializeField] private AUnityController playerController;
        [SerializeField] private EnemySpawner enemySpawner;
        [SerializeField] private CombatSessionBehaviour combatSession;
        [SerializeField] private SurvivalGrowthBridge growth;
        [SerializeField] private DropSpawner drops;
        [SerializeField] private CombatRunLevelAsset levelSettings;
        [SerializeField] private CameraFollow2D cameraFollow;
        // M7 可绑定实现 IRunSettlementSink 的正式持久化组件；空引用时不伪造金币余额。
        [SerializeField] private MonoBehaviour settlementReceiver;
        private readonly HashSet<object> _pauseReasons = new HashSet<object>();
        private float _resumeTimeScale = 1;
        private CombatantBehaviour _playerCombat;
        private Vector3 _playerStart;
        private bool _ready, _starting, _ending, _matchEnded = true;
        public CombatSessionBehaviour CombatSession => combatSession;
        public SurvivalGrowthBridge Growth => growth;
        public DropSpawner Drops => drops;
        public EnemySpawner Enemies => enemySpawner;
        public RunProgress Progress { get; private set; }
        public UpgradeService Upgrades { get; private set; }
        public SurvivalPhase Phase { get; private set; }
        public APawn PlayerPawn => playerPawn;
        public AUnityController PlayerController => playerController;
        public CombatantBehaviour PlayerCombat => _playerCombat;
        public bool IsPaused => _pauseReasons.Count > 0;
        public double SurvivalSeconds => Progress == null ? 0 : Progress.IsRunning ? combatSession.Runtime.Time : Progress.SurvivalSeconds;
        public long? SettlementBalance { get; private set; }
        public bool CanStart => _ready && !_starting && !_ending && Phase != SurvivalPhase.Playing;
        /// <summary>每局完成清理后只发布一次；直接关闭/卸载场景不发布结算。</summary>
        public event Action<RunProgress> RunCompleted;

        public override void StartPlay()
        {
            base.StartPlay();
            if (playerPawn == null || playerController == null || combatSession == null || growth == null ||
                drops == null || enemySpawner == null || levelSettings == null || cameraFollow == null)
            { Debug.LogError("[LifeSurvivor] Assign all formal GameMode references.", this); return; }
            if (settlementReceiver != null && !(settlementReceiver is IRunSettlementSink))
            { Debug.LogError("[LifeSurvivor] Settlement receiver must implement IRunSettlementSink.", this); return; }
            _playerStart = playerPawn.transform.position;
            _playerCombat = playerPawn.GetComponent<CombatantBehaviour>();
            if (_playerCombat == null) throw new InvalidOperationException("Player needs CombatantBehaviour.");
            playerController.InputPlane = MovementInputPlane.XY;
            playerController.Possess(playerPawn);
            if (playerController.ControlledPawn != playerPawn || playerPawn.Controller != playerController)
                throw new InvalidOperationException("Could not possess the active player.");
            Time.timeScale = 1; Phase = SurvivalPhase.MainMenu; _ready = true;
            playerPawn.StopSimulation();
        }

        /// <summary>由开始/再来一局按钮调用；同帧重复点击不会重建两份会话。</summary>
        public void StartRun()
        {
            if (!CanStart) return;
            _starting = true;
            try
            {
                Time.timeScale = 1; _resumeTimeScale = 1; _pauseReasons.Clear();
                playerPawn.StopSimulation();
                playerPawn.transform.position = _playerStart;
                var body = playerPawn.GetComponent<Rigidbody2D>();
                body.position = _playerStart; body.rotation = 0;
                cameraFollow.SetTarget(playerPawn.transform);
                _matchEnded = false; SettlementBalance = null;
                StartMatch(); combatSession.StartSession(GameState);
                _playerCombat.Died -= OnPlayerDeath; _playerCombat.Died += OnPlayerDeath;
                growth.StartRun(_playerCombat, combatSession);
                var levels = combatSession.Runtime.Catalog.Get<RunLevelDefinition>(levelSettings.Data.Id);
                Progress = new RunProgress(_playerCombat.Target.Identity.Session, levels);
                Phase = SurvivalPhase.Playing;
                Upgrades = new UpgradeService(this, levels);
                playerPawn.GetComponent<CharacterVisual>()?.ResetAnimation();
                drops.StartRun(enemySpawner, combatSession, _playerCombat, Progress);
                enemySpawner.StartSpawning(playerPawn, GameState, combatSession);
            }
            catch
            {
                // 初始化失败不能生成一份虚假的死亡收益，也不能留下半开的计时域。
                Finish(RunEndReason.Defeated, false);
                Phase = SurvivalPhase.MainMenu;
                throw;
            }
            finally { _starting = false; }
        }
        private void OnPlayerDeath(DamageResult result) => EndMatch();

        /// <summary>菜单、升级、观察台各持稳定原因，最后一个原因解除才恢复原倍率。</summary>
        public void SetPaused(object reason, bool paused)
        {
            if (reason == null) throw new ArgumentNullException(nameof(reason));
            if (_matchEnded || Progress == null || !Progress.IsRunning) return;
            bool wasPaused = IsPaused;
            if (paused) _pauseReasons.Add(reason); else _pauseReasons.Remove(reason);
            if (!wasPaused && IsPaused) _resumeTimeScale = Time.timeScale;
            combatSession.SetPaused(reason, paused);
            if (IsPaused) { Time.timeScale = 0; playerPawn.StopSimulation(); }
            else if (wasPaused) Time.timeScale = _resumeTimeScale;
        }
        public override void EndMatch() => Finish(RunEndReason.Defeated, true);

        /// <summary>升级选择不可绕过；只有暂停菜单的确认按钮提交主动结束。</summary>
        public void EndVoluntarily()
        { if (Phase == SurvivalPhase.Playing && Upgrades?.AwaitingChoice != true) Finish(RunEndReason.Voluntary, true); }

        private void Finish(RunEndReason reason, bool publish)
        {
            if (_matchEnded || _ending) return;
            _ending = true; _matchEnded = true;
            try
            {
                Progress?.Stop(combatSession?.Runtime?.Time ?? 0, reason);
            }
            finally
            {
                try
                {
                    // 停止入口后正常归还敌人/掉落，再结束战斗域，避免旧回调进入下一局。
                    Upgrades?.Dispose(); Upgrades = null;
                    enemySpawner?.StopRun(); drops?.StopRun(); combatSession?.EndSession();
                    growth?.StopRun(); playerPawn?.StopSimulation();
                    if (_playerCombat != null) _playerCombat.Died -= OnPlayerDeath;
                    if (IsPaused) Time.timeScale = _resumeTimeScale;
                    _pauseReasons.Clear(); base.EndMatch();
                    Phase = publish ? SurvivalPhase.Settlement : SurvivalPhase.MainMenu;
                    if (publish && Progress != null)
                    {
                        if (settlementReceiver is IRunSettlementSink sink) SettlementBalance = sink.Settle(Progress);
                        RunCompleted?.Invoke(Progress);
                    }
                }
                finally { _ending = false; }
            }
        }
        public void ReturnToMenu()
        {
            if (Phase != SurvivalPhase.Settlement || _ending) return;
            Phase = SurvivalPhase.MainMenu; Time.timeScale = 1;
            GameState.SetMatchState(AGameState.EMatchState.WaitingToStart);
        }
        protected override void OnDestroy()
        {
            // 关窗口或切场景不等同结算；未结算金币不发布给持久化入口。
            try { Finish(RunEndReason.Defeated, false); }
            finally { if (_playerCombat != null) _playerCombat.Died -= OnPlayerDeath; base.OnDestroy(); }
        }
    }
}
