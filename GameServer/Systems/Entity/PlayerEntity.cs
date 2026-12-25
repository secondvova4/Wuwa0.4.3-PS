using GameServer.Systems.Entity.Component;
using GameServer.Systems.Notify;
using Protocol;

namespace GameServer.Systems.Entity;
internal class PlayerEntity : EntityBase
{
    public PlayerEntity(long id, int configId, int playerId, IGameActionListener listener) : base(id, listener)
    {
        ConfigId = configId;
        PlayerId = playerId;
    }

    public int ConfigId { get; }
    public int PlayerId { get; }

    public bool IsCurrentRole { get; set; }

    public int WeaponId
    {
        get => ComponentSystem.Get<EntityEquipComponent>().WeaponId;
        set => ComponentSystem.Get<EntityEquipComponent>().WeaponId = value;
    }

    public int Health
    {
        get => ComponentSystem.Get<EntityAttributeComponent>().GetAttribute(EAttributeType.Life);
        set => ComponentSystem.Get<EntityAttributeComponent>().SetAttribute(EAttributeType.Life, value);
    }

    public int HealthMax
    {
        get => ComponentSystem.Get<EntityAttributeComponent>().GetAttribute(EAttributeType.LifeMax);
        set => ComponentSystem.Get<EntityAttributeComponent>().SetAttribute(EAttributeType.LifeMax, value);
    }

    public override void OnCreate()
    {
        base.OnCreate();

        EntityVisionSkillComponent visionSkillComponent = ComponentSystem.Create<EntityVisionSkillComponent>();
        visionSkillComponent.SetExploreTool(1001);

        _ = ComponentSystem.Create<EntityEquipComponent>();
        EntityAttributeComponent attributeComponent = ComponentSystem.Create<EntityAttributeComponent>();
        attributeComponent.SetAttribute(EAttributeType.AttackSpeed, 10000);

        // TODO: temporary solution to enable glider and wall run, should implement proper buff management.
        EntityFightBuffComponent fightBuffComponent = ComponentSystem.Get<EntityFightBuffComponent>();
        fightBuffComponent.BuffInfoList.Add(new FightBuffInformation
        {
            BuffId = 3004,
            EntityId = Id,
            InstigatorId = Id,

            Duration = -1,
            LeftDuration = -1,
            Level = 1,
            StackCount = 1
        });

        fightBuffComponent.BuffInfoList.Add(new FightBuffInformation
        {
            BuffId = 3003,
            EntityId = Id,
            InstigatorId = Id,

            Duration = -1,
            LeftDuration = -1,
            Level = 1,
            StackCount = 1
        });
    }

    public override void Activate()
    {
        base.Activate();
    }

    public EEntityType CustomEntityType { get; set; } = EEntityType.Player;
    public override EEntityType Type => CustomEntityType;

    public EntityConfigType CustomConfigType { get; set; } = EntityConfigType.Character;
    public override EntityConfigType ConfigType => CustomConfigType;

    public override bool IsVisible => IsCurrentRole || IsConcomitant;

    public override EntityPb Pb
    {
        get
        {
            EntityPb pb = new()
            {
                Id = Id,
                EntityType = (int)Type,
                ConfigType = (int)ConfigType,
                EntityState = 1,
                ConfigId = ConfigId,
                Pos = Pos,
                Rot = Rot,
                PlayerId = PlayerId,
                LivingStatus = (int)LivingStatus,
                IsVisible = true,
                Enable = true,
                InitLinearVelocity = new(),
                InitPos = Pos.Clone()
            };

            pb.ComponentPbs.AddRange(ComponentSystem.Pb);

            return pb;
        }
    }
}

