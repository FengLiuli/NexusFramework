using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using NexusFramework;
using NexusFramework.DataCarrier;
using NexusFramework.GAS.ECS;
using NexusFramework.GAS.Events;

namespace NexusFramework.GAS.Demo
{
    public class DemoSceneManager : MonoBehaviour
    {
        [Header("UI References")]
        public Text logText;
        public int maxLogLines = 10;

        [Header("Unit Settings")]
        public string playerName = "Hero";
        public string enemyName = "Goblin";
        public float playerMaxHp = 500f;
        public float playerMaxMp = 200f;
        public float playerAttack = 30f;
        public float enemyMaxHp = 500f;

        private enum StartupState { CreateUnits, AwaitingCreation, AwaitingSetup, Ready, Failed }

        private GASArchitecture _arch;
        private StartupState _startupState;
        private int _pendingStartupRequests;
        private int _playerCarrier;
        private int _enemyCarrier;

        private GameObject _playerGo;
        private GameObject _enemyGo;
        private DemoUnitUI _playerUI;
        private DemoUnitUI _enemyUI;

        private Text _logText;
        private string _logLines = "";
        private int _frameCount;

        void Awake()
        {
            _logText = logText;
            AddLog("Initializing GAS...");
        }

        void Start()
        {
            _arch = new DemoGameArchitecture();
            _arch.Initialize();
            var carriers = _arch.GetService<ICarrierService>();
            if (carriers.RegisterType("Hero") == 0 || carriers.RegisterType("Enemy") == 0)
            {
                FailStartup("Could not register Demo carrier types.");
                return;
            }
            RegisterEvents();
            AddLog("GAS Architecture initialized.");
        }

        void Update()
        {
            var architecture = _arch;
            if (architecture == null || !architecture.TryBeginFrame()) return;

            try
            {
                // 开帧会发布上一帧的回执；只在回执全部成功后推进启动阶段。
                switch (_startupState)
                {
                    case StartupState.CreateUnits:
                        RequestUnits();
                        break;
                    case StartupState.AwaitingCreation when _pendingStartupRequests == 0:
                        SetupUnits();
                        break;
                    case StartupState.AwaitingSetup when _pendingStartupRequests == 0:
                        RefreshUI();
                        _startupState = StartupState.Ready;
                        AddLog("Demo ready! Q=Fireball W=Heal E=Poison R=Buff");
                        break;
                    case StartupState.Ready:
                        if (++_frameCount % 10 == 0) RefreshUI();
                        HandleInput();
                        break;
                }
            }
            catch (Exception error) when (_startupState != StartupState.Ready)
            {
                FailStartup($"Demo initialization failed: {error.Message}");
                throw;
            }
            finally
            {
                architecture.EndFrame(Time.deltaTime);
            }
        }

        void OnDestroy()
        {
            if (_arch != null)
            {
                AddLog("Shutting down...");
                var architecture = _arch;
                _arch = null;
                architecture.Dispose();
            }
        }

        // ── Units ──

        private void RequestUnits()
        {
            _startupState = StartupState.AwaitingCreation;
            _playerGo = CreateUnitGo(playerName, new Vector3(-5f, 0.5f, 0f), Color.blue);
            _enemyGo = CreateUnitGo(enemyName, new Vector3(5f, 0.5f, 0f), Color.red);
            TrackStartupRequest(_arch.RequestCreateGASCarrier("Hero", go: _playerGo), "Player creation", id => _playerCarrier = id);
            TrackStartupRequest(_arch.RequestCreateGASCarrier("Enemy", go: _enemyGo), "Enemy creation", id => _enemyCarrier = id);
        }

        private void SetupUnits()
        {
            _startupState = StartupState.AwaitingSetup;
            _playerUI = _playerGo.AddComponent<DemoUnitUI>();
            _playerUI.unitDisplayName = playerName;
            _playerUI.Initialize(_playerCarrier, this, playerMaxHp, playerMaxMp);
            AddLog($"Player: {_playerCarrier}");

            _enemyUI = _enemyGo.AddComponent<DemoUnitUI>();
            _enemyUI.unitDisplayName = enemyName;
            _enemyUI.Initialize(_enemyCarrier, this, enemyMaxHp, 0f);
            AddLog($"Enemy: {_enemyCarrier}");

            RequestAttributes(_playerCarrier, playerMaxHp, playerMaxMp, playerAttack);
            RequestAttributes(_enemyCarrier, enemyMaxHp, 0f, 0f);
            for (int code = 1001; code <= 1004; code++)
                TrackStartupRequest(_arch.RequestGrantAbility(_playerCarrier, code), $"Grant skill {code}");
        }

        private void TrackStartupRequest(CarrierBatchResult request, string description, Action<int> onSuccess = null)
        {
            if (request.State == CarrierBatchState.Executed)
                Complete(request.Results);
            else if (request.Receipt is { } receipt)
            {
                _pendingStartupRequests++;
                if (!receipt.TryRegisterCompletion(OnReceipt)) OnReceipt(receipt);
            }
            else
                FailStartup($"{description} was rejected.");

            void OnReceipt(CarrierBatchReceipt completed)
            {
                _pendingStartupRequests--;
                if (_arch != null) Complete(completed.Results);
            }

            void Complete(IReadOnlyList<CarrierOperationResult> results)
            {
                if (results.Count == 0)
                {
                    FailStartup($"{description} returned no operation results.");
                    return;
                }

                // 创建批次包含创建载体和启用 GAS；只有每项都成功才使用新 ID。
                foreach (var result in results)
                {
                    if (result.Success) continue;
                    FailStartup($"{description} failed: {result.Status}.");
                    return;
                }

                if (onSuccess == null) return;
                if (results[0].CarrierId > 0)
                    onSuccess(results[0].CarrierId);
                else
                    FailStartup($"{description} returned no carrier ID.");
            }
        }

        private void FailStartup(string message)
        {
            _startupState = StartupState.Failed;
            AddLog(message);
        }

        private GameObject CreateUnitGo(string name, Vector3 pos, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = name;
            go.transform.position = pos;
            go.transform.localScale = new Vector3(0.8f, 1f, 0.8f);
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;
            go.GetComponent<Renderer>().material.color = color;
            return go;
        }

        private void RequestAttributes(int carrierId, float hp, float mp, float attack)
        {
            var attributes = new List<BattleAttributeDefinition>(3);
            if (hp > 0) attributes.Add(new BattleAttributeDefinition(1, hp, 0f, 9999f));
            if (mp > 0) attributes.Add(new BattleAttributeDefinition(2, mp, 0f, 9999f));
            if (attack > 0) attributes.Add(new BattleAttributeDefinition(3, attack));
            if (attributes.Count > 0)
                TrackStartupRequest(_arch.RequestAttributeSet(carrierId, 1, attributes), $"Attribute setup for carrier {carrierId}");
        }

        // ── UI ──

        private void RefreshUI()
        {
            if (_playerUI != null)
            {
                if (_arch.TryGetAttribute(_playerCarrier, 1, 1, out float hp))
                    _playerUI.UpdateHp(hp, playerMaxHp);
                if (_arch.TryGetAttribute(_playerCarrier, 1, 2, out float mp))
                    _playerUI.UpdateMp(mp, playerMaxMp);
            }
            if (_enemyUI != null && _arch.TryGetAttribute(_enemyCarrier, 1, 1, out float enemyHp))
                _enemyUI.UpdateHp(enemyHp, enemyMaxHp);
        }

        // ── Events ──

        private void RegisterEvents()
        {
            _arch.RegisterEvent<GASAttributeChangedEvent>(e =>
            {
                string un = e.CarrierId.Equals(_playerCarrier) ? playerName : enemyName;
                string an = e.AttrCode switch { 1 => "HP", 2 => "MP", 3 => "ATK", _ => $"Attr" };
                AddLog($"{un} {an}: {e.OldValue:F0} → {e.NewValue:F0}");
            });
            _arch.RegisterEvent<GASAbilityActivatedEvent>(e =>
            {
                string n = e.AbilityCode switch { 1001 => "Fireball", 1002 => "Heal", 1003 => "PoisonStrike", 1004 => "PowerBuff", _ => $"#{e.AbilityCode}" };
                AddLog($"{(e.Success ? "✓" : "✗")} {n}");
            });
        }

        // ── Input ──

        void HandleInput()
        {
            if (Input.GetKeyDown(KeyCode.Q)) TryActivate(1001);
            if (Input.GetKeyDown(KeyCode.W)) TryActivate(1002);
            if (Input.GetKeyDown(KeyCode.E)) TryActivate(1003);
            if (Input.GetKeyDown(KeyCode.R)) TryActivate(1004);
            if (Input.GetKeyDown(KeyCode.F1)) PrintDebug();
        }

        void TryActivate(int code)
        {
            if (_startupState != StartupState.Ready || _arch == null) return;
            var request = _arch.RequestActivateAbility(_playerCarrier, code);
            if (request.State == CarrierBatchState.Rejected)
                AddLog($"Skill #{code} request was rejected.");
            else if (request.Receipt is { } receipt)
            {
                AddLog($"Skill #{code} requested.");
                if (!receipt.TryRegisterCompletion(OnReceipt)) OnReceipt(receipt);
            }

            void OnReceipt(CarrierBatchReceipt completed)
            {
                if (_arch != null && completed.Results.Count == 1 && !completed.Results[0].Success)
                    AddLog($"Skill #{code} request failed: {completed.Results[0].Status}.");
            }
        }

        void PrintDebug()
        {
            if (_startupState != StartupState.Ready || _arch == null) return;
            AddLog($"{playerName}: HP={ReadAttribute(_playerCarrier, 1)}/{playerMaxHp} MP={ReadAttribute(_playerCarrier, 2)}/{playerMaxMp} ATK={ReadAttribute(_playerCarrier, 3)}");
            AddLog($"{enemyName}: HP={ReadAttribute(_enemyCarrier, 1)}/{enemyMaxHp}");

            string ReadAttribute(int carrier, int code) =>
                _arch.TryGetAttribute(carrier, 1, code, out float value) ? $"{value:F0}" : "N/A";
        }

        // ── Log ──

        void AddLog(string msg)
        {
            Debug.Log($"[Demo] {msg}");
            _logLines = $"[{Time.frameCount}] {msg}\n" + _logLines;
            if (_logText != null) _logText.text = _logLines;
        }

        public int GetPlayerCarrier() => _playerCarrier;
        public int GetEnemyCarrier() => _enemyCarrier;

        /// <summary>供 Editor 测试：模拟技能快捷键</summary>
        public void SimulateQ() => TryActivate(1001);
        public void SimulateW() => TryActivate(1002);
        public void SimulateE() => TryActivate(1003);
        public void SimulateR() => TryActivate(1004);
        public void SimulateF1() => PrintDebug();
    }
}
