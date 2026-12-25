using Google.Protobuf;
using Core.Config;
using GameServer.Controllers.Attributes;
using GameServer.Extensions.Logic;
using GameServer.Models;
using GameServer.Network;
using GameServer.Settings;
using GameServer.Systems.Entity;
using GameServer.Systems.Entity.Component;
using GameServer.Systems.Event;
using GameServer.Systems.Notify;
using Microsoft.Extensions.Options;
using Protocol;

namespace GameServer.Controllers;
internal class CreatureController : Controller
{
    private static readonly Dictionary<int, int> MonsterPropMap = LoadMonsterPropMap();
    private readonly List<(float X, float Y, DateTime RespawnAt)> _deadPositions = [];
    private DateTime _pendingAiPushAt = DateTime.MinValue;
    private static readonly TimeSpan MonsterRespawnDelay = TimeSpan.FromMinutes(2);
    private static Dictionary<int, int> LoadMonsterPropMap()
    {
        string[] paths =
        [
            Path.Combine(AppContext.BaseDirectory, "data", "monster_props.json"),
            Path.Combine("data", "monster_props.json")
        ];

        foreach (string path in paths)
        {
            if (File.Exists(path))
            {
                var raw = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path))!;
                Console.WriteLine($"[SPAWN] Loaded {raw.Count} monster props from {path}");
                return raw.ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value);
            }
        }

        Console.WriteLine("[SPAWN] WARNING: monster_props.json not found!");
        return new();
    }
    private const float DynamicSpawnRadius = 8500;
    private const float DynamicSpawnPositionDelta = 4500;
    
    private readonly EntitySystem _entitySystem;
    private readonly EntityFactory _entityFactory;
    private readonly ModelManager _modelManager;
    private readonly ConfigManager _configManager;
    private readonly IGameActionListener _listener;

    private readonly GameplayFeatureSettings _gameplayFeatures;
    private readonly Vector _lastDynamicSpawnPos;

    public CreatureController(PlayerSession session, EntitySystem entitySystem, EntityFactory entityFactory, ModelManager modelManager, ConfigManager configManager, IOptions<GameplayFeatureSettings> gameplayFeatures, IGameActionListener listener) : base(session)
    {
        _entitySystem = entitySystem;
        _entityFactory = entityFactory;
        _modelManager = modelManager;
        _configManager = configManager;
        _listener = listener;
        _gameplayFeatures = gameplayFeatures.Value;

        _lastDynamicSpawnPos = new();
    }

    public async Task JoinScene(int instanceId)
    {
        _modelManager.Creature.SetSceneLoadingData(instanceId);
        CreateTeamPlayerEntities();
        CreateWorldEntities();

        await _listener.OnJoinedScene(CreateSceneInfo(), 0);
    }

    private async Task UnlockMovementTagsAsync()
    {
        CombatReceivePackNotify notify = new();
        int handleId = 1000;

        foreach (PlayerEntity playerEntity in GetPlayerEntities())
        {
            foreach (int buffId in new[] { 3003, 3004 })
            {
                notify.Data.Add(new CombatReceiveData
                {
                    CombatNotifyData = new CombatNotifyData
                    {
                        CombatCommon = new CombatCommon
                        {
                            EntityId = playerEntity.Id
                        },
                        ApplyGameplayEffectNotify = new ApplyGameplayEffectNotify
                        {
                            Handle = handleId++,
                            Id = buffId,
                            Level = 1f,
                            EntityId = playerEntity.Id,
                            InstigatorId = playerEntity.Id
                        }
                    }
                });
            }
        }

        await Session.Push(MessageId.CombatReceivePackNotify, notify);
        await PushConcomitantsAiControlAsync();
    }

    private async Task PushConcomitantsAiControlAsync()
    {
        Ai_AiControlSwitchNotify aiSwitchNotify = new();
        foreach (PlayerEntity playerEntity in GetPlayerEntities())
        {
            if (playerEntity.ComponentSystem.TryGet<EntityConcomitantsComponent>(out var concomitants))
            {
                foreach (long dollId in concomitants.CustomEntityIds)
                {
                    aiSwitchNotify.AiControlSwitchInfos.Add(new Ai_AiControlSwitch
                    {
                        EntityId = dollId,
                        AiInfo = new Ai_AiInformation(),
                        PlayerId = _modelManager.Player.Id
                    });
                }
            }
        }

        if (aiSwitchNotify.AiControlSwitchInfos.Count > 0)
        {
            await Session.Push((MessageId)1504, aiSwitchNotify);
        }
    }

    [NetEvent(MessageId.SceneLoadingFinishRequest)]
    public async Task<RpcResult> OnSceneLoadingFinishRequest()
    {
        _modelManager.Creature.OnWorldDone();
        await UpdateAiHate();
        await UnlockMovementTagsAsync();

        return Response(MessageId.SceneLoadingFinishResponse, new SceneLoadingFinishResponse());
    }

    [NetEvent(MessageId.UseSkillRequest)]
    public RpcResult OnUseSkillRequest(UseSkillRequest request)
    {
        UseSkillResponse response = new()
        {
            SkillSingleId = request.SkillSingleId,
            UseSkillInfo = request.UseSkillInfo,
            ErrorCode = 0
        };
        return Response(MessageId.UseSkillResponse, response);
    }

    [NetEvent(MessageId.SkillRequest)]
    public RpcResult OnSkillRequest(SkillRequest request)
    {
        SkillResponse response = new()
        {
            ErrorCode = 0
        };
        return Response(MessageId.SkillResponse, response);
    }

    [NetEvent(MessageId.EndSkillRequest)]
    public RpcResult OnEndSkillRequest(EndSkillRequest request)
    {
        EndSkillResponse response = new()
        {
            SkillSingleId = request.SkillSingleId,
            UseSkillInfo = request.UseSkillInfo
        };
        return Response(MessageId.EndSkillResponse, response);
    }
    
    [NetEvent(MessageId.MoveInfosPush)]
    public async Task OnMoveInfosPush(MoveInfosPush push, EventSystem eventSystem)
    {
        if (push.MoveInfos.Count > 0)
        {
            MoveReplaySample sample = push.MoveInfos[^1];
            PlayerEntity? player = GetPlayerEntity();
            if (player != null)
            {
                if (sample.Location != null) player.Pos.MergeFrom(sample.Location);
                if (sample.Rotation != null) player.Rot.MergeFrom(sample.Rotation);
                await eventSystem.Emit(GameEventType.PlayerPositionChanged);
            }
        }

        await PushMonstersAiControlAsync();
    }

    [NetEvent(MessageId.AttributeChangedRequest)]
    public async Task<RpcResult> OnAttributeChangedRequest(AttributeChangedRequest request)
    {
        EntityBase? entity = _entitySystem.Get<EntityBase>(request.Id);
        if (entity != null)
        {
            EntityAttributeComponent attrComp = entity.ComponentSystem.Get<EntityAttributeComponent>();
            bool isDead = false;

            foreach (GameplayAttributeData attr in request.Attributes)
            {
                int val = attr.CurrentValue != 0 ? attr.CurrentValue : attr.BaseValue;
                attrComp.SetAttribute((EAttributeType)attr.AttributeType, val);

                if (attr.AttributeType == (int)EAttributeType.Life && attr.CurrentValue <= 0)
                {
                    isDead = true;
                }
            }

            if (entity is MonsterEntity monster)
            {
                if (isDead)
                {
                    _deadPositions.Add((monster.Pos.X, monster.Pos.Y, DateTime.UtcNow + MonsterRespawnDelay));
                    _entitySystem.Destroy([monster]);
                }
                else if (monster.AiPushCount < 2)
                {
                    monster.AiPushCount++;
                    PlayerEntity? player = GetPlayerEntity();
                    Ai_AiInformation aiInfo = new();
                    if (player != null)
                    {
                        aiInfo.HateList.Add(new Ai_AiHateEntity { EntityId = player.Id, HatredValue = 100 });
                    }
                    Ai_AiControlSwitchNotify notify = new();
                    notify.AiControlSwitchInfos.Add(new Ai_AiControlSwitch
                    {
                        EntityId = monster.Id,
                        AiInfo = aiInfo,
                        PlayerId = _modelManager.Player.Id
                    });
                    await Session.Push((MessageId)1504, notify);
                }
            }
            
            if (entity is PlayerEntity deadPlayer && isDead)
            {
                List<PlayerEntity> team = GetPlayerEntities().ToList();
                PlayerEntity? nextAlive = team.FirstOrDefault(p =>
                    p.Id != deadPlayer.Id &&
                    p.ComponentSystem.Get<EntityAttributeComponent>().GetAttribute(EAttributeType.Life) > 0);

                if (nextAlive != null)
                {
                    await _listener.OnPlayerFightRoleInfoUpdated(_modelManager.Player.Id, GetFightRoleInfos());
                    await SwitchPlayerEntity(nextAlive.ConfigId);
                    await Session.Push(MessageId.SwitchRoleNotify, new SwitchRoleNotify
                    {
                        PlayerId = _modelManager.Player.Id,
                        UpEntityId = nextAlive.Id,
                        DownEntityId = deadPlayer.Id
                    });
                    await Session.Push(MessageId.DieSwitchRoleNotify, new DieSwitchRoleNotify());
                }
                else
                {
                    // Погибли все 3 героя — воскрешаем весь отряд
                    PlayerReviveNotify reviveNotify = new()
                    {
                        PlayerId = _modelManager.Player.Id,
                        ReviveType = 1,
                        Location = deadPlayer.Pos,
                        Rotator = deadPlayer.Rot
                    };

                    foreach (PlayerEntity member in team)
                    {
                        EntityAttributeComponent memberAttr = member.ComponentSystem.Get<EntityAttributeComponent>();
                        int maxHp = memberAttr.GetAttribute(EAttributeType.LifeMax);
                        if (maxHp <= 0) maxHp = 826;
                        memberAttr.SetAttribute(EAttributeType.Life, maxHp);

                        reviveNotify.ReviveRoleInfos.Add(new ReviveRoleInformation
                        {
                            EntityId = member.Id,
                            CurHpAttribute = new GameplayAttributeData
                            {
                                AttributeType = (int)EAttributeType.Life,
                                BaseValue = maxHp,
                                CurrentValue = maxHp
                            }
                        });
                    }

                    PlayerEntity firstHero = team.First();
                    await _listener.OnPlayerFightRoleInfoUpdated(_modelManager.Player.Id, GetFightRoleInfos());
                    await Session.Push(MessageId.PlayerReviveNotify, reviveNotify);
                    await SwitchPlayerEntity(firstHero.ConfigId);
                }
            }
        }

        return Response(MessageId.AttributeChangedResponse, new AttributeChangedResponse());
    }

    [NetEvent(MessageId.EntityActiveRequest)]
    public RpcResult OnEntityActiveRequest(EntityActiveRequest request)
    {
        DateTime readyAt = DateTime.UtcNow.AddSeconds(2);
        foreach (MonsterEntity monster in _entitySystem.EnumerateEntities()
            .OfType<MonsterEntity>()
            .Where(m => m.AiPushCount == 0))
        {
            monster.AiReadyAt = readyAt;
        }

        return Response(MessageId.EntityActiveResponse, new EntityActiveResponse());
    }

    public async Task PushMonstersAiControlAsync()
    {
        DateTime now = DateTime.UtcNow;
        PlayerEntity? player = GetPlayerEntity();
        Ai_AiControlSwitchNotify notify = new();

        foreach (MonsterEntity monster in _entitySystem.EnumerateEntities()
            .OfType<MonsterEntity>()
            .Where(m => m.AiReadyAt != DateTime.MaxValue && m.AiPushCount < 2 && now >= m.AiReadyAt))
        {
            monster.AiPushCount++;
            monster.AiReadyAt = now.AddSeconds(2);

            Ai_AiInformation aiInfo = new();
            if (player != null)
            {
                aiInfo.HateList.Add(new Ai_AiHateEntity
                {
                    EntityId = player.Id,
                    HatredValue = 1000
                });
            }

            notify.AiControlSwitchInfos.Add(new Ai_AiControlSwitch
            {
                EntityId = monster.Id,
                AiInfo = aiInfo,
                PlayerId = _modelManager.Player.Id
            });
        }

        if (notify.AiControlSwitchInfos.Count > 0)
        {
            await Session.Push((MessageId)1504, notify);
        }
    }
    
    [GameEvent(GameEventType.FormationUpdated)]
    public async Task OnFormationUpdated()
    {
        PlayerEntity[] oldPlayers = GetPlayerEntities().ToArray();
        PlayerEntity? prevLeader = oldPlayers.FirstOrDefault(p => p.IsCurrentRole) ?? oldPlayers.FirstOrDefault();
        Vector? savedPos = prevLeader?.Pos.Clone();
        Rotator? savedRot = prevLeader?.Rot.Clone();

        List<EntityBase> toDestroy = [.. oldPlayers];
        foreach (PlayerEntity oldPlayer in oldPlayers)
        {
            if (oldPlayer.ComponentSystem.TryGet<EntityConcomitantsComponent>(out var concomitants))
            {
                foreach (long dollId in concomitants.CustomEntityIds)
                {
                    EntityBase? doll = _entitySystem.Get<EntityBase>(dollId);
                    if (doll != null)
                    {
                        toDestroy.Add(doll);
                    }
                }
            }
        }

        if (savedPos != null) _modelManager.Player.Position.MergeFrom(savedPos);

        _entitySystem.Destroy(toDestroy.ToArray());
        CreateTeamPlayerEntities();

        PlayerEntity[] newPlayers = GetPlayerEntities().ToArray();
        foreach (PlayerEntity p in newPlayers)
        {
            if (savedPos != null) p.Pos.MergeFrom(savedPos);
            if (savedRot != null) p.Rot.MergeFrom(savedRot);
        }

        _modelManager.Creature.PlayerEntityId = newPlayers[0].Id;

        await Session.Push(MessageId.NewChangeTeamCharacterNotify, new NewChangeTeamCharacterNotify
        {
            PlayerId = _modelManager.Player.Id,
            DownIdList = { toDestroy.Select(e => e.Id) },
            EntityIds = { newPlayers.Select(p => p.Id) },
            FightEntityId = newPlayers[0].Id
        });

        await UpdateAiHate();
        await Task.Delay(1000);
        await UnlockMovementTagsAsync();
        await PushConcomitantsAiControlAsync();
    }

    [GameEvent(GameEventType.PlayerPositionChanged)]
    public async Task OnPlayerPositionChanged()
    {
        PlayerEntity? player = GetPlayerEntity();
        if (player == null) return;

        _modelManager.Player.Position.MergeFrom(player.Pos);

        if (_lastDynamicSpawnPos.GetDistance(_modelManager.Player.Position) >= DynamicSpawnPositionDelta)
        {
            _lastDynamicSpawnPos.MergeFrom(_modelManager.Player.Position);
            await SpawnDynamicEntities();
            ClearInactiveEntities();
        }
    }

    [GameEvent(GameEventType.VisionSkillChanged)]
    public async Task OnVisionSkillChanged()
    {
        PlayerEntity? playerEntity = GetPlayerEntity();
        if (playerEntity == null) return;

        EntityVisionSkillComponent visionSkillComponent = playerEntity.ComponentSystem.Get<EntityVisionSkillComponent>();

        VisionSkillChangeNotify skillChangeNotify = new() { EntityId = playerEntity.Id };
        skillChangeNotify.VisionSkillInfos.AddRange(visionSkillComponent.Skills);

        await Session.Push(MessageId.VisionSkillChangeNotify, skillChangeNotify);
    }

    public PlayerEntity? GetPlayerEntity()
    {
        return _entitySystem.Get<PlayerEntity>(_modelManager.Creature.PlayerEntityId);
    }

    public PlayerEntity? GetPlayerEntityByRoleId(int roleId)
    {
        return _entitySystem.EnumerateEntities()
        .FirstOrDefault(e => e is PlayerEntity playerEntity && playerEntity.ConfigId == roleId && playerEntity.PlayerId == _modelManager.Player.Id) as PlayerEntity;
    }

    public IEnumerable<PlayerEntity> GetPlayerEntities()
    {
        return _entitySystem.EnumerateEntities()
        .Where(e => e is PlayerEntity entity && entity.PlayerId == _modelManager.Player.Id)
        .Cast<PlayerEntity>();
    }

    public async Task SwitchPlayerEntity(int roleId)
    {
        PlayerEntity? prevEntity = GetPlayerEntity();
        if (prevEntity == null) return;

        prevEntity.IsCurrentRole = false;

        if (_entitySystem.EnumerateEntities().FirstOrDefault(e => e is PlayerEntity playerEntity && playerEntity.ConfigId == roleId) is not PlayerEntity newEntity) return;

        _modelManager.Creature.PlayerEntityId = newEntity.Id;
        newEntity.IsCurrentRole = true;

        newEntity.Pos.MergeFrom(prevEntity.Pos);
        newEntity.Rot.MergeFrom(prevEntity.Rot);

        await UpdateAiHate();
        await UnlockMovementTagsAsync();
        await PushConcomitantsAiControlAsync();
    }

    public Task UpdateAiHate()
    {
        return Task.CompletedTask;
    }

    private SceneInformation CreateSceneInfo()
    {
        List<PlayerEntity> teamEntities = GetPlayerEntities().ToList();
        return new()
        {
            InstanceId = _modelManager.Creature.InstanceId != 0 ? _modelManager.Creature.InstanceId : 1,
            OwnerId = _modelManager.Player.Id,
            Mode = 0,
            Hour = 12,
            Minute = 0,
            AoiData = new PlayerSceneAoiData { Entities = { _entitySystem.Pb } },
            FightRoleInfos = { GetFightRoleInfos() },
            PlayerInfos =
            {
                new ScenePlayerInformation
                {
                    PlayerId = _modelManager.Player.Id,
                    Level = 1,
                    IsOffline = false,
                    Location = _modelManager.Player.Position,
                    PlayerName = _modelManager.Player.Name,
                    RoleList = { teamEntities.Select(e => (uint)e.ConfigId) },
                    RoleEntityIds = { teamEntities.Select(e => e.Id) }
                }
            }
        };
    }

    private IEnumerable<FightRoleInformation> GetFightRoleInfos()
    {
        return GetPlayerEntities().Select(playerEntity => new FightRoleInformation
        {
            PlayerId = _modelManager.Player.Id,
            PlayerName = _modelManager.Player.Name,
            CurHp = playerEntity.Health,
            MaxHp = playerEntity.HealthMax,
            IsControl = playerEntity.Id == _modelManager.Creature.PlayerEntityId,
            RoleId = playerEntity.ConfigId
        });
    }

    private void CreateTeamPlayerEntities()
    {
        PlayerEntity[] playerEntities = new PlayerEntity[_modelManager.Formation.RoleIds.Length];

        for (int i = 0; i != _modelManager.Formation.RoleIds.Length; i++)
        {
            int roleId = _modelManager.Formation.RoleIds[i];

            PlayerEntity entity = _entityFactory.CreatePlayer(roleId, _modelManager.Player.Id);
            RoleInfoConfig? cfg = _configManager.GetConfig<RoleInfoConfig>(roleId);
            entity.WeaponId = RoleController.GetDefaultWeaponId(cfg);
            entity.Pos = _modelManager.Player.Position.Clone();
            entity.IsCurrentRole = i == 0;
            roleInfo? roleInfo = _modelManager.Roles.GetRoleById(roleId);
            if (roleInfo == null)
            {
                roleInfo = _modelManager.Roles.Create(roleId);
            }

            EntityAttributeComponent attrComp = entity.ComponentSystem.Get<EntityAttributeComponent>();
            attrComp.SetAll(roleInfo.GetAttributeList());
            attrComp.SetAttribute(EAttributeType.AttackSpeed, 10000);
            attrComp.SetAttribute(EAttributeType.AutoAttackSpeed, 10000);
            attrComp.SetAttribute(EAttributeType.CastAttackSpeed, 10000);
            attrComp.SetAttribute((EAttributeType)12, 5000);

            CreateConcomitants(entity);

            int equippedWeapon = _modelManager.Inventory.GetEquippedWeapon(roleId)?.Id ?? 0;
            if (equippedWeapon == 0)
            {
                RoleInfoConfig? roleCfg = _configManager.GetConfig<RoleInfoConfig>(roleId);
                equippedWeapon = RoleController.GetDefaultWeaponId(roleCfg);
            }
            entity.WeaponId = equippedWeapon;

            if (i == 0) _modelManager.Creature.PlayerEntityId = entity.Id;

            if (_gameplayFeatures.UnlimitedEnergy)
            {
                attrComp.SetAttribute(EAttributeType.EnergyMax, 0);
            }

            /*if (_gameplayFeatures.UnlimitedEnergy)
            {
                attrComp.SetAttribute(EAttributeType.EnergyMax, 0);
                attrComp.SetAttribute(EAttributeType.SpecialEnergy1Max, 0);
                attrComp.SetAttribute(EAttributeType.SpecialEnergy2Max, 0);
                attrComp.SetAttribute(EAttributeType.SpecialEnergy3Max, 0);
                attrComp.SetAttribute(EAttributeType.SpecialEnergy4Max, 0);
            }*/ //Unlimited Energy

            playerEntities[i] = entity;
        }

        _entitySystem.Add(playerEntities);
    }

    private void CreateConcomitants(PlayerEntity entity)
    {
        (int templateId, int summonConfigId) = entity.ConfigId switch
        {
            1302 => (652000001, 10070301), // Иньлинь (кукла Запстринг)
            1103 => (657000000, 100701),   // Байчжи (дух Ютань)
            1301 => (651000000, 10070401), // Кальчаро (призрачный двойник)
            1403 => (652000000, 10070201), // Аалто (туманный клон)
            _ => (-1, -1)
        };

        if (templateId != -1)
        {
            PlayerEntity concomitant = _entityFactory.CreatePlayer(templateId, 0);
            concomitant.CustomEntityType = EEntityType.Monster;
            concomitant.CustomConfigType = EntityConfigType.Template;
            concomitant.Pos = entity.Pos.Clone();

            EntityConcomitantsComponent concomitants = entity.ComponentSystem.Create<EntityConcomitantsComponent>();
            concomitants.CustomEntityIds.Clear();
            concomitants.VisionEntityId = concomitant.Id;
            concomitants.CustomEntityIds.Add(concomitant.Id);

            EntitySummonerComponent summoner = concomitant.ComponentSystem.Create<EntitySummonerComponent>();
            summoner.SummonerId = entity.Id;
            summoner.SummonConfigId = summonConfigId;
            summoner.SummonType = 0;
            summoner.PlayerId = _modelManager.Player.Id;

            concomitant.InitProps(_configManager.GetConfig<BasePropertyConfig>(entity.ConfigId)!);
            EntityAttributeComponent dollAttr = concomitant.ComponentSystem.Get<EntityAttributeComponent>();
            dollAttr.SetAttribute(EAttributeType.AttackSpeed, 10000);
            dollAttr.SetAttribute(EAttributeType.AutoAttackSpeed, 10000);
            dollAttr.SetAttribute(EAttributeType.CastAttackSpeed, 10000);
            _entitySystem.Add([concomitant]);
        }
    }

    private void CreateWorldEntities()
    {
        _lastDynamicSpawnPos.MergeFrom(_modelManager.Player.Position.Clone());
        SpawnDynamicEntities();
    }

    private void ClearInactiveEntities()
    {
        _entitySystem.Destroy(_entitySystem.EnumerateEntities()
            .Where(e => e is MonsterEntity && e.DynamicId != 0 &&
            e.Pos.GetDistance(_modelManager.Player.Position) > DynamicSpawnRadius).ToArray());
    }

    [NetEvent((MessageId)1544)]
    public async Task<RpcResult> OnAiControlSwitchRequest()
    {
        Ai_AiControlSwitchNotify notify = new();
        foreach (MonsterEntity monster in _entitySystem.EnumerateEntities().OfType<MonsterEntity>())
        {
            notify.AiControlSwitchInfos.Add(new Ai_AiControlSwitch
            {
                EntityId = monster.Id,
                AiInfo = new Ai_AiInformation(),
                PlayerId = _modelManager.Player.Id
            });
        }

        if (notify.AiControlSwitchInfos.Count > 0)
        {
            await Session.Push((MessageId)1504, notify);
        }

        return Response((MessageId)1545, new Ai_AiControlSwitchResponse());
    }

    [NetEvent((MessageId)1505)]
    public RpcResult OnAiInformationRequest() => Response((MessageId)1506, new Ai_AiInformationResponse());

    private Task SpawnDynamicEntities()
    {
        DateTime now = DateTime.UtcNow;
        _deadPositions.RemoveAll(d => now >= d.RespawnAt);
        
        PlayerEntity? player = GetPlayerEntity();
        if (player == null) return Task.CompletedTask;

        float playerCfgX = player.Pos.X * 10000f;
        float playerCfgY = player.Pos.Y * 10000f;
        const float spawnRadiusCfg = 55000000f;

        IEnumerable<LevelEntityConfig> entitiesToSpawn = _configManager.Enumerate<LevelEntityConfig>()
            .Where(e => e.MapId == 8
                        && !string.IsNullOrEmpty(e.BlueprintType)
                        && MonsterPropMap.ContainsKey(e.EntityId)
                        && (e.BlueprintType.StartsWith("Monster", StringComparison.OrdinalIgnoreCase)
                            || e.BlueprintType.StartsWith("Boss", StringComparison.OrdinalIgnoreCase))
                        && e.Transform.Length != 0
                        && Math.Abs(e.Transform[0].X - playerCfgX) <= spawnRadiusCfg
                        && Math.Abs(e.Transform[0].Y - playerCfgY) <= spawnRadiusCfg);

        List<MonsterEntity> spawnMonsters = [];

        foreach (LevelEntityConfig levelEntity in entitiesToSpawn)
        {
            if (_entitySystem.HasDynamicEntity(levelEntity.EntityId)) continue;

            float posX = levelEntity.Transform[0].X / 10000f;
            float posY = levelEntity.Transform[0].Y / 10000f;

            bool isOnRespawnCooldown = _deadPositions.Any(d => Math.Floor(Math.Max(Math.Abs(d.X - posX), Math.Abs(d.Y - posY)) / 2500f) == 0);
            if (isOnRespawnCooldown) continue;

            var existingMonsters = _entitySystem.EnumerateEntities().OfType<MonsterEntity>().Concat(spawnMonsters);
            bool hasDuplicate = existingMonsters.Any(m => Math.Floor(Math.Max(Math.Abs(m.Pos.X - posX), Math.Abs(m.Pos.Y - posY)) / 350f) == 0);
            if (hasDuplicate) continue;

            MonsterEntity monster = _entityFactory.CreateMonster(levelEntity.EntityId);
            monster.AiReadyAt = DateTime.UtcNow.AddSeconds(2);
            monster.Pos = new()
            {
                X = posX,
                Y = posY,
                Z = levelEntity.Transform[0].Z / 10000f
            };

            if (levelEntity.Transform.Length != 1)
            {
                monster.Rot = new()
                {
                    Pitch = 0f,
                    Yaw = levelEntity.Transform[1].Y,
                    Roll = 0f
                };
            }  

            int propId = MonsterPropMap.TryGetValue(levelEntity.EntityId, out int mappedPropId)
                ? mappedPropId
                : 600000100;

            BasePropertyConfig? propCfg = _configManager.GetConfig<BasePropertyConfig>(propId)
                ?? _configManager.GetConfig<BasePropertyConfig>(600000100);
            if (propCfg != null) monster.InitProps(propCfg);

            spawnMonsters.Add(monster);
        }

        if (spawnMonsters.Count > 0)
        {
            Console.WriteLine($"[SPAWN] Spawned {spawnMonsters.Count} monsters near player ({player.Pos.X:F2}, {player.Pos.Y:F2})");
            _entitySystem.Add(spawnMonsters.ToArray());
        }

        return Task.CompletedTask;
    }
}


