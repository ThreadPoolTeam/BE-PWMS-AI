namespace Authentication.Application.Features.GetAntiforgery;

public interface IGetAntiforgery
{
    AntiforgeryResponse Execute();
}

internal interface IAntiforgeryRequestToken
{
    string Issue();
}

internal sealed class GetAntiforgeryHandler(IAntiforgeryRequestToken issuer) : IGetAntiforgery
{
    public AntiforgeryResponse Execute() => new(issuer.Issue());
}
