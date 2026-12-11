using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    public enum SurvivalPhase
    {
        MainMenu,
        Playing,
        Settlement
    }

    /// <summary>提交已冻结的对局结果，返回保存后的永久余额。</summary>
    public interface IRunSettlementSink
    {
        long Settle(RunProgress result);
    }

    /// <summary>
    /// 管理主菜单、对局和结算阶段，协调战斗、成长、掉落及存档。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ATopDownGameMode : AGameMode
    {
        [SerializeField]
        private APawn playerPawn;
        [SerializeField]
        private AUnityController playerController;
        [SerializeField]
        private AEnemySpawner enemySpawner;
        [SerializeField]
        private ACombatSessionBehaviour combatSession;
        [SerializeField]
        private SurvivalGrowthBridge growth;
        [SerializeField]
        private ADropSpawner drops;
        [SerializeField]
        private CombatRunLevelAsset levelSettings;
        [SerializeField]
        private ACameraFollow2D cameraFollow;
        [SerializeField]
        private CombatFeedbackSystem feedback;
        [SerializeField]
        private PlayerSkills playerSkills;
        // 绑定唯一永久进度适配器；清理完成后才提交冻结的本局结果。
        [SerializeField]
        private MonoBehaviour settlementReceiver;
        private readonly HashSet<object> _pauseReasons = new HashSet<object>();
        private float _resumeTimeScale = 1;
        private CombatantBehaviour _playerCombat;
        private Vector3 _playerStart;
        private bool _ready;
        private bool _starting;
        private bool _ending;
        private bool _matchEnded = true;
        private bool _destroying;
        private SurvivalRunUIEvents _uiEvents;

        public ACombatSessionBehaviour CombatSession => combatSession;

        public PlayerSkills PlayerSkills => playerSkills;

        public SurvivalGrowthBridge Growth => growth;

        public ADropSpawner Drops => drops;

        public AEnemySpawner Enemies => enemySpawner;

        public RunProgress Progress
        {
            get;
            private set;
        }

        public UpgradeService Upgrades
        {
            get;
            private set;
        }

        public SurvivalPhase Phase
        {
            get;
            private set;
        }

        public APawn PlayerPawn => playerPawn;

        public AUnityController PlayerController => playerController;

        public CombatantBehaviour PlayerCombat => _playerCombat;

        public bool IsPaused => _pauseReasons.Count > 0;

        public double SurvivalSeconds => Progress == null ? 0 : Progress.IsRunning ? combatSession.Runtime.Time : Progress.SurvivalSeconds;

        public long? SettlementBalance
        {
            get;
            private set;
        }

        public PermanentProgressBehaviour Permanent => settlementReceiver as PermanentProgressBehaviour;

        public bool SettlementPending
        {
            get;
            private set;
        }

        public string SettlementError
        {
            get;
            private set;
        } = "";

        public bool CanStart => _ready && !_starting && !_ending && !SettlementPending && Permanent?.IsReady == true && Phase != SurvivalPhase.Playing;

        /// <summary>每局完成清理后只发布一次；直接关闭/卸载场景不发布结算。</summary>
        public event Action<RunProgress> RunCompleted;

        public override void StartPlay()
        {
            base.StartPlay();
            if (playerPawn == null || playerController == null || combatSession == null || growth == null ||
                drops == null || enemySpawner == null || levelSettings == null || cameraFollow == null)
            {
                Debug.LogError("[LifeSurvivor] Assign all formal GameMode references.", this);
                return;
            }
            if (Permanent == null)
            {
                Debug.LogError("[LifeSurvivor] Assign the unique PermanentProgressBehaviour settlement receiver.", this);
                return;
            }
            Permanent.Reload();
            _playerStart = playerPawn.transform.position;
            _playerCombat = playerPawn.GetComponent<CombatantBehaviour>();
            if (_playerCombat == null)
            {
                throw new InvalidOperationException("Player needs CombatantBehaviour.");
            }

            if (playerSkills == null || playerSkills.gameObject != playerPawn.gameObject || !playerSkills.enabled)
            {
                throw new InvalidOperationException("PlayerSkills 必须启用并挂在玩家 Actor 上，GameMode 只保留引用。");
            }

            playerController.InputPlane = MovementInputPlane.XY;
            playerController.Possess(playerPawn);
            if (playerController.ControlledPawn != playerPawn || playerPawn.Controller != playerController)
            {
                throw new InvalidOperationException("Could not possess the active player.");
            }

            Time.timeScale = 1;
            Phase = SurvivalPhase.MainMenu;
            _ready = true;
            playerPawn.StopSimulation();
            NotifyUI(SurvivalUIChange.All);
        }

        /// <summary>由开始/再来一局按钮调用；同帧重复点击不会重建两份会话。</summary>
        public void StartRun()
        {
            if (!CanStart)
            {
                return;
            }

            _starting = true;
            try
            {
                // 在创建 TimerScope、出生身份和玩家之前读取同一份持久化状态，永久 Buff 仍由原桥重建。
                if (!Permanent.PrepareRun(growth))
                {
                    return;
                }

                Time.timeScale = 1;
                _resumeTimeScale = 1;
                _pauseReasons.Clear();
                playerPawn.StopSimulation();
                playerPawn.transform.position = _playerStart;
                var body = playerPawn.GetComponent<Rigidbody2D>();
                body.position = _playerStart;
                body.rotation = 0;
                cameraFollow.SetTarget(playerPawn.transform);
                _matchEnded = false;
                SettlementBalance = null;
                SettlementError = "";
                StartMatch();
                combatSession.StartSession(GameState);
                TryFeedback(view => view.BeginRun(combatSession));
                _playerCombat.Died -= OnPlayerDeath;
                _playerCombat.Died += OnPlayerDeath;
                var beforeFill = growth.PrepareRun(_playerCombat);
                var levels = combatSession.Runtime.Catalog.Get<RunLevelDefinition>(levelSettings.Data.Id);
                playerPawn.StartActorComponents(new SurvivalActorContext(_playerCombat, combatSession, beforeFill, created =>
{
    // 战斗出生先就绪，再创建唯一流程数据；随后由 Actor 启动表现与玩家技能。
    Progress = new RunProgress(created.Target.Identity.Session, levels);
    Phase = SurvivalPhase.Playing;
    Upgrades = new UpgradeService(this, levels);
}, gameMode: this));
                drops.StartRun(enemySpawner, combatSession, _playerCombat, Progress, playerSkills?.Runtime);
                enemySpawner.StartSpawning(playerPawn, GameState, combatSession);
                _uiEvents = new SurvivalRunUIEvents(this);
            }
            catch
            {
                // 初始化失败不能生成一份虚假的死亡收益，也不能留下半开的计时域。
                Finish(RunEndReason.Defeated, false);
                Phase = SurvivalPhase.MainMenu;
                throw;
            }
            finally
            {
                _starting = false;
                NotifyUI(SurvivalUIChange.All);
            }
        }

        private void OnPlayerDeath(DamageResult result) => EndMatch();

        /// <summary>菜单、升级、观察台各持稳定原因，最后一个原因解除才恢复原倍率。</summary>
        public void SetPaused(object reason, bool paused)
        {
            if (reason == null)
            {
                throw new ArgumentNullException(nameof(reason));
            }

            if (_matchEnded || Progress == null || !Progress.IsRunning)
            {
                return;
            }

            bool wasPaused = IsPaused;
            if (paused)
            {
                _pauseReasons.Add(reason);
            }
            else
            {
                _pauseReasons.Remove(reason);
            }

            if (!wasPaused && IsPaused)
            {
                _resumeTimeScale = Time.timeScale;
            }

            if (wasPaused != IsPaused)
            {
                playerSkills?.InvalidateInput();
            }

            combatSession.SetPaused(reason, paused);
            if (IsPaused)
            {
                Time.timeScale = 0;
                playerPawn.StopSimulation();
            }
            else if (wasPaused)
            {
                Time.timeScale = _resumeTimeScale;
            }

            if (wasPaused != IsPaused)
            {
                NotifyUI(SurvivalUIChange.Flow);
            }
        }

        public override void EndMatch() => Finish(RunEndReason.Defeated, true);

        /// <summary>升级选择不可绕过；只有暂停菜单的确认按钮提交主动结束。</summary>
        public void EndVoluntarily()
        {
            if (Phase == SurvivalPhase.Playing && Upgrades?.AwaitingChoice != true)
            {
                Finish(RunEndReason.Voluntary, true);
            }
        }

        private void Finish(RunEndReason reason, bool publish)
        {
            if (_matchEnded || _ending)
            {
                return;
            }

            _ending = true;
            _matchEnded = true;
            // 先解绑本局 UI 源和整秒通知，清池引起的属性变化不能再送往新界面。
            _uiEvents?.Dispose();
            _uiEvents = null;
            try
            {
                Progress?.Stop(combatSession?.Runtime?.Time ?? 0, reason);
            }
            finally
            {
                try
                {
                    // 停止入口后正常归还敌人/掉落，再结束战斗域，避免旧回调进入下一局。
                    Upgrades?.Dispose();
                    Upgrades = null;
                    playerPawn?.StopActorComponents();
                    enemySpawner?.StopRun();
                    drops?.StopRun();
                    combatSession?.EndSession();
                    growth?.StopRun();
                    playerPawn?.StopSimulation();
                    if (_playerCombat != null)
                    {
                        _playerCombat.Died -= OnPlayerDeath;
                    }

                    if (IsPaused)
                    {
                        Time.timeScale = _resumeTimeScale;
                    }

                    _pauseReasons.Clear();
                    base.EndMatch();
                    Phase = publish ? SurvivalPhase.Settlement : SurvivalPhase.MainMenu;
                    // 在原结束清理完成后显示玩家死亡残影；没有等待特效或延后结算。
                    TryFeedback(view => view.EndRun(publish && reason == RunEndReason.Defeated));
                    if (publish && Progress != null)
                    {
                        SettlementPending = true;
                        SubmitSettlement();
                        RunCompleted?.Invoke(Progress);
                    }
                }
                finally
                {
                    _ending = false;
                    NotifyUI(SurvivalUIChange.All);
                }
            }
        }

        public void ReturnToMenu()
        {
            if (Phase != SurvivalPhase.Settlement || _ending || SettlementPending)
            {
                return;
            }

            Phase = SurvivalPhase.MainMenu;
            Time.timeScale = 1;
            GameState.SetMatchState(AGameState.EMatchState.WaitingToStart);
            TryFeedback(view => view.ReturnToMenu());
            Permanent.Reload();
            NotifyUI(SurvivalUIChange.All);
        }

        /// <summary>写盘失败时保留冻结结果与结算页；重试不会重新清池或再次发布 RunCompleted。</summary>
        public void RetrySettlement()
        {
            if (Phase != SurvivalPhase.Settlement || !SettlementPending || _ending)
            {
                return;
            }

            if (!Permanent.Reload())
            {
                SettlementError = Permanent.Error;
                NotifyUI(SurvivalUIChange.Flow);
                return;
            }
            SubmitSettlement();
            NotifyUI(SurvivalUIChange.Flow);
        }

        private void SubmitSettlement()
        {
            try
            {
                SettlementBalance = ((IRunSettlementSink)settlementReceiver).Settle(Progress);
                SettlementPending = false;
                SettlementError = "";
            }
            catch (Exception error)
            {
                SettlementBalance = null;
                SettlementError = error.Message;
                Debug.LogWarning("[LifeSurvivor] 结算尚未保存：" + error.Message, this);
            }
        }

        private void TryFeedback(Action<CombatFeedbackSystem> action)
        {
            if (feedback == null)
            {
                return;
            }

            try
            {
                action(feedback);
            }
            catch (Exception error)
            {
                Debug.LogException(error, feedback);
            }
        }

        /// <summary>状态提交后只排显示通知，派发时视图读取最新状态；不在战斗回调内改 Canvas。</summary>
        internal void NotifyUI(SurvivalUIChange changes, long effectHandle = 0)
        {
            if (!_destroying && GamePlayArchitecture.EventSystem.HasInstance)
            {
                GamePlayArchitecture.EventSystem.Instance.Trigger(new SurvivalUIChanged(this, changes, effectHandle));
            }
        }

        protected override void OnDestroy()
        {
            _destroying = true;
            _uiEvents?.Dispose();
            _uiEvents = null;
            // 关窗口或切场景不等同结算；未结算金币不发布给持久化入口。
            try
            {
                Finish(RunEndReason.Defeated, false);
            }
            finally
            {
                if (_playerCombat != null)
                {
                    _playerCombat.Died -= OnPlayerDeath;
                }

                base.OnDestroy();
            }
        }
    }
}
