namespace GameServer.Models;

internal class FormationModel
{
    public int[] RoleIds { get; private set; }

    public FormationModel()
    {
        RoleIds = new int[] { 1402 };
    }

    public void Set(int[] roleIds)
    {
        int[] validRoles = roleIds.Take(3).ToArray();
        RoleIds = validRoles.Length > 0 ? validRoles : new int[] { 1402 };
    }
}