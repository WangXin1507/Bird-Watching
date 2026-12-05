// Wind.hlsl : returns a displaced world-space position
void Wind_float(
    float3 PositionWS,   // Position node (World)
    float3 PivotWS,      // Object node > Position
    float3 NormalWS,     // Normal Vector node (World)
    float  Time,         // Time node > Time
    float2 WindDir,      // XZ wind direction
    float  Strength,     // main bend amount (meters at full height)
    float  Speed,        // main sway speed
    float  GustFreq,     // how quickly gusts roll across the world
    float  Flutter,      // small per-leaf jitter amount
    float  FlutterSpeed,
    float  Height,       // rough plant height; sets where bending reaches full strength
    float  Mask,         // 1, or vertex color R if the model has it painted
    out float3 OutPositionWS)
{
    float2 dir = normalize(WindDir + 1e-5);

    // 0 at the pivot, 1 at Height. Squaring it keeps the base stiff and curves the bend
    float h = saturate((PositionWS.y - PivotWS.y) / max(Height, 1e-3));
    float bendW = h * h * Mask;

    // Phase from the pivot so neighboring plants don't sway in sync
    float phase = dot(PivotWS.xz, float2(0.13, 0.27));
    float gust  = sin(Time * Speed * 0.37 + dot(PivotWS.xz, dir) * GustFreq) * 0.5 + 0.5;
    float sway  = sin(Time * Speed + phase) * 0.35 + gust;

    float3 bend = float3(dir.x, 0, dir.y) * sway * Strength * bendW;

    // High-frequency flutter along the normal, different for each vertex
    float f = sin(Time * FlutterSpeed + dot(PositionWS, float3(1.7, 2.3, 1.1)) * 4.0);
    float3 flutter = NormalWS * f * Flutter * h * Mask;

    float3 p = PositionWS + bend + flutter;

    // Keep each vertex's distance from the pivot so cards bend in an arc instead of stretching
    float3 rel     = p - PivotWS;
    float  origLen = length(PositionWS - PivotWS);
    OutPositionWS  = PivotWS + rel * (origLen / max(length(rel), 1e-4));
}