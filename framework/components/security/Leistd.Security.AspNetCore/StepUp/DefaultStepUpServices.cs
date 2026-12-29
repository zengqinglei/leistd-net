using System.Security.Claims;
using Microsoft.Extensions.Options;

namespace Leistd.Security.AspNetCore.StepUp;

internal sealed class OptionsStepUpPolicyProvider(IOptionsMonitor<StepUpOptions> options) : IStepUpPolicyProvider
{
    public Task<StepUpPolicy> GetAsync(CancellationToken cancellationToken = default)
    {
        var current = options.CurrentValue;
        return Task.FromResult(new StepUpPolicy(current.Enabled, current.MaxAge));
    }
}

internal sealed class NoSecondFactorExemption : ISecondFactorStatus
{
    public Task<bool> HasSecondFactorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}
