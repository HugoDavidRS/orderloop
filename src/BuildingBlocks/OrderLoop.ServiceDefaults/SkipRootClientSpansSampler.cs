using System.Diagnostics;
using OpenTelemetry.Trace;

namespace OrderLoop.ServiceDefaults;

/// <summary>
/// Descarta los spans de cliente que no tienen padre. En estos servicios solo los generan las
/// consultas de fondo (el sondeo del outbox cada 500 ms, los health checks) y llenarían el
/// visor de trazas de ruido. Las consultas hechas dentro de una petición o de un mensaje sí
/// tienen padre y se conservan.
/// </summary>
internal sealed class SkipRootClientSpansSampler : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters) =>
        samplingParameters.Kind == ActivityKind.Client
            ? new SamplingResult(SamplingDecision.Drop)
            : new SamplingResult(SamplingDecision.RecordAndSample);
}
