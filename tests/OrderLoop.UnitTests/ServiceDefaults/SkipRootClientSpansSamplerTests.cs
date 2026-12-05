using System.Diagnostics;
using OpenTelemetry.Trace;
using OrderLoop.ServiceDefaults;

namespace OrderLoop.UnitTests.ServiceDefaults;

public sealed class SkipRootClientSpansSamplerTests
{
    private static readonly ParentBasedSampler Sampler = new(new SkipRootClientSpansSampler());

    private static SamplingDecision Decide(ActivityKind kind, bool withParent)
    {
        var parent = withParent
            ? new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            : default;
        return Sampler.ShouldSample(new SamplingParameters(parent, ActivityTraceId.CreateRandom(), "x", kind)).Decision;
    }

    [Fact]
    public void Consulta_sin_padre_se_descarta() =>
        Assert.Equal(SamplingDecision.Drop, Decide(ActivityKind.Client, withParent: false));

    [Fact]
    public void Consulta_dentro_de_una_peticion_se_conserva() =>
        Assert.Equal(SamplingDecision.RecordAndSample, Decide(ActivityKind.Client, withParent: true));

    [Theory]
    [InlineData(ActivityKind.Server)]
    [InlineData(ActivityKind.Consumer)]
    [InlineData(ActivityKind.Producer)]
    public void Raices_que_no_son_cliente_se_conservan(ActivityKind kind) =>
        Assert.Equal(SamplingDecision.RecordAndSample, Decide(kind, withParent: false));
}
