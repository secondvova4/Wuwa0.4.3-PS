using Protocol;

namespace GameServer.Systems.Entity.Component;
internal class EntitySummonerComponent : EntityComponentBase
{
    public override EntityComponentType Type => (EntityComponentType)5;
    public int SummonConfigId { get; set; }
    public int SummonType { get; set; }
    public long SummonerId { get; set; }
    public int PlayerId { get; set; }
    public int SummonSkillId { get; set; }

    public override EntityComponentPb Pb => new()
    {
        SummonerComponent = new()
        {
            SummonCfgId = SummonConfigId,
            SummonerId = SummonerId,
            SummonSkillId = SummonSkillId,
            IsConcomitantEntity = true
        }
    };
}