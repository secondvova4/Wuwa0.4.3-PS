using GameServer.Systems.Entity.Component;
using GameServer.Systems.Notify;
using Protocol;

namespace GameServer.Systems.Entity;
internal class MonsterEntity : EntityBase
{
    public MonsterEntity(long id, int configId, IGameActionListener listener) : base(id, listener)
    {
        ConfigId = configId;
    }

    public int ConfigId { get; }
    public int AiPushCount { get; set; }
    public DateTime AiReadyAt { get; set; } = DateTime.MaxValue;
    public bool IsDying { get; set; }
    
    public override EEntityType Type => EEntityType.Monster;
    public override EntityConfigType ConfigType => EntityConfigType.Level;

    public override void OnCreate()
    {
        base.OnCreate();

        EntityAttributeComponent attributeComponent = ComponentSystem.Create<EntityAttributeComponent>();
        attributeComponent.SetAttribute(EAttributeType.HardnessMax, 100);
        attributeComponent.SetAttribute(EAttributeType.Hardness, 100);
        attributeComponent.SetAttribute(EAttributeType.HardnessRecover, 10);
        attributeComponent.SetAttribute(EAttributeType.HardnessPunishTime, 3000);
        attributeComponent.SetAttribute(EAttributeType.ToughMax, 100);
        attributeComponent.SetAttribute(EAttributeType.Tough, 0);
        attributeComponent.SetAttribute(EAttributeType.ToughRecover, 0);

        attributeComponent.SetAttribute(EAttributeType.Atk, 50);
        attributeComponent.SetAttribute(EAttributeType.Def, 10);
        attributeComponent.SetAttribute(EAttributeType.Crit, 500);
        attributeComponent.SetAttribute(EAttributeType.CritDamage, 15000);
        attributeComponent.SetAttribute(EAttributeType.EnergyMax, 10000);
        attributeComponent.SetAttribute(EAttributeType.Energy, 10000);
        attributeComponent.SetAttribute(EAttributeType.EnergyEfficiency, 10000);

        attributeComponent.SetAttribute(EAttributeType.LifeMax, 100);
        attributeComponent.SetAttribute(EAttributeType.Life, 100);
        attributeComponent.SetAttribute(EAttributeType.AttackSpeed, 10000);
        attributeComponent.SetAttribute(EAttributeType.AutoAttackSpeed, 10000);
        attributeComponent.SetAttribute(EAttributeType.CastAttackSpeed, 10000);
        attributeComponent.SetAttribute((EAttributeType)12, 10000);

        State = (EntityState)3;

        EntityFsmComponent fsm = ComponentSystem.Create<EntityFsmComponent>();
        fsm.Fsms.Add(0);
        fsm.Fsms.Add(0);
        fsm.Fsms.Add(0);

        _ = ComponentSystem.Create<EntityMonsterAiComponent>();
    }

    public override EntityPb Pb
    {
        get
        {
            EntityPb pb = new()
            {
                Id = Id,
                EntityType = (int)Type,
                ConfigType = (int)ConfigType,
                EntityState = (int)State,
                ConfigId = ConfigId,
                Pos = Pos,
                Rot = Rot,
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
