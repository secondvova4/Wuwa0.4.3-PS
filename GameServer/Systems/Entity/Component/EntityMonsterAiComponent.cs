using Protocol;

namespace GameServer.Systems.Entity.Component;
internal class EntityMonsterAiComponent : EntityComponentBase
{
    public int AiTeamInitId { get; set; }
    public override EntityComponentType Type => EntityComponentType.MonsterAi;



    public override EntityComponentPb Pb => new()
    {
        MonsterAiComponentPb = new MonsterAiComponentPb
        {

        }
    };
}


