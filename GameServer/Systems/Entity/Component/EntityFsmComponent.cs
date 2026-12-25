using Protocol;

namespace GameServer.Systems.Entity.Component;
internal class EntityFsmComponent : EntityComponentBase
{
    public override EntityComponentType Type => (EntityComponentType)0;
    public List<int> Fsms { get; } = [];

    public override EntityComponentPb Pb => new();
}


