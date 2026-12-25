using Protocol;

namespace GameServer.Systems.Entity.Component;
internal class EntityLogicStateComponent : EntityComponentBase
{


    public EntityLogicStateComponent()
    {

    }

    public override EntityComponentType Type => EntityComponentType.LogicState;

    public override EntityComponentPb Pb => new()
    {
        LogicStateComponentPb = new()
        {

        }
    };
}

