namespace Portal.Application.Authentication.Ports.Outbound;

public interface IPortalSessionIssuer
{
    ClientSession Issue(ClientUser user);
}
