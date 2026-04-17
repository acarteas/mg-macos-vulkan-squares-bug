matrix View;
matrix Projection;
float PresentationTimeSeconds;
float4 ParticleBaseColor;
float4 ParticleTopColor;

struct VSInput
{
    float3 Position : POSITION0;
    float2 TexCoord : TEXCOORD0;
    float4 ParticleData : TEXCOORD1;
};

struct VSOutput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
    float4 ParticleData : TEXCOORD1;
    float3 SamplePosition : TEXCOORD2;
    float LocalVerticalFraction : TEXCOORD3;
};

VSOutput VSMain(VSInput input)
{
    VSOutput output = (VSOutput)0;
    float intensity = saturate(input.ParticleData.x);
    float emitterSeed = input.ParticleData.y;
    float plumeFraction = saturate(input.ParticleData.z);
    float localVerticalFraction = saturate(1.0f - input.TexCoord.y);
    float someTime = PresentationTimeSeconds;
    float swayAngle = (someTime * 0.44f) + (emitterSeed * 7.4f) + (plumeFraction * 8.2f);
    float swayAmount =
        (0.002f + (plumeFraction * plumeFraction * 0.030f))
        * lerp(0.60f, 1.0f, intensity);
    float curlAmount =
        sin((someTime * 0.92f) + (plumeFraction * 5.0f) + (emitterSeed * 4.6f))
        * (0.002f + (plumeFraction * 0.010f));
    float billowPulse =
        sin((someTime * 0.78f) + (plumeFraction * 7.0f) + (emitterSeed * 8.7f))
        * (0.001f + (plumeFraction * plumeFraction * 0.012f));
    float3 animatedPosition = input.Position;
    animatedPosition.xy +=
        float2(cos(swayAngle), sin(swayAngle * 0.91f)) * (swayAmount + curlAmount + billowPulse);
    animatedPosition.xy +=
        float2(
            sin((someTime * 0.52f) + (animatedPosition.z * 0.9f) + (emitterSeed * 4.1f)),
            cos((someTime * 0.46f) + (animatedPosition.z * 0.8f) + (plumeFraction * 5.2f))
        ) * (0.001f + (plumeFraction * plumeFraction * 0.010f));
    animatedPosition.z +=
        sin((someTime * 0.84f) + (plumeFraction * 6.4f) + (emitterSeed * 5.6f))
        * (0.002f + (plumeFraction * 0.008f));

    float4 worldPosition = float4(animatedPosition, 1.0f);
    float4 viewPosition = mul(worldPosition, View);
    output.Position = mul(viewPosition, Projection);
    output.TexCoord = input.TexCoord;
    output.ParticleData = input.ParticleData;
    output.SamplePosition = animatedPosition;
    output.LocalVerticalFraction = localVerticalFraction;
    return output;
}

float Hash13(float3 samplePoint)
{
    samplePoint = frac(samplePoint * 0.1031f);
    samplePoint += dot(samplePoint, samplePoint.yzx + 33.33f);
    return frac((samplePoint.x + samplePoint.y) * samplePoint.z);
}

float ValueNoise(float3 samplePoint)
{
    float3 cellBase = floor(samplePoint);
    float3 cellFraction = frac(samplePoint);
    float3 smoothFraction = cellFraction * cellFraction * (3.0f - (2.0f * cellFraction));

    float sample000 = Hash13(cellBase + float3(0.0f, 0.0f, 0.0f));
    float sample100 = Hash13(cellBase + float3(1.0f, 0.0f, 0.0f));
    float sample010 = Hash13(cellBase + float3(0.0f, 1.0f, 0.0f));
    float sample110 = Hash13(cellBase + float3(1.0f, 1.0f, 0.0f));
    float sample001 = Hash13(cellBase + float3(0.0f, 0.0f, 1.0f));
    float sample101 = Hash13(cellBase + float3(1.0f, 0.0f, 1.0f));
    float sample011 = Hash13(cellBase + float3(0.0f, 1.0f, 1.0f));
    float sample111 = Hash13(cellBase + float3(1.0f, 1.0f, 1.0f));

    float sampleX00 = lerp(sample000, sample100, smoothFraction.x);
    float sampleX10 = lerp(sample010, sample110, smoothFraction.x);
    float sampleX01 = lerp(sample001, sample101, smoothFraction.x);
    float sampleX11 = lerp(sample011, sample111, smoothFraction.x);
    float sampleY0 = lerp(sampleX00, sampleX10, smoothFraction.y);
    float sampleY1 = lerp(sampleX01, sampleX11, smoothFraction.y);
    return lerp(sampleY0, sampleY1, smoothFraction.z);
}

float FractalNoise(float3 samplePoint)
{
    float noiseValue = 0.0f;
    float amplitude = 0.6f;
    float frequency = 1.0f;

    [unroll]
    for (int octaveIndex = 0; octaveIndex < 4; octaveIndex++)
    {
        noiseValue += ValueNoise(samplePoint * frequency) * amplitude;
        frequency *= 2.03f;
        amplitude *= 0.5f;
    }

    return noiseValue;
}

float4 PSMain(VSOutput input) : SV_Target0
{
    float intensity = saturate(input.ParticleData.x);
    float emitterSeed = input.ParticleData.y;
    float plumeFraction = saturate(input.ParticleData.z);
    float noiseScale = max(input.ParticleData.w, 0.01f);
    float localVerticalFraction = saturate(input.LocalVerticalFraction);
    float2 centeredUv = (input.TexCoord * 2.0f) - 1.0f;
    float someTime = PresentationTimeSeconds;
    float horizontalDrift =
        sin((someTime * 0.36f) + (plumeFraction * 4.2f) + (emitterSeed * 4.8f))
        * (0.010f + (plumeFraction * plumeFraction * 0.035f));
    float verticalStretch = 1.0f + (sin((someTime * 0.68f) + (emitterSeed * 7.3f)) * 0.03f);
    float flowTime = someTime * 0.40f;

    float3 bulkNoiseSamplePoint =
        (input.SamplePosition * (noiseScale * 0.34f))
        + float3(
            emitterSeed * 13.7f,
            (plumeFraction * 5.2f) + (flowTime * 0.10f),
            (localVerticalFraction * 0.8f) - (flowTime * 0.50f)
        );
    float3 plumeNoiseSamplePoint =
        (input.SamplePosition * (noiseScale * 0.72f))
        + float3(
            (plumeFraction * 8.2f) + (localVerticalFraction * 0.6f) + (flowTime * 0.22f),
            (emitterSeed * 5.4f) - (flowTime * 0.14f),
            flowTime * 0.8f
        );
    float3 detailNoiseSamplePoint =
        (input.SamplePosition * (noiseScale * 1.30f))
        + float3(
            (emitterSeed * 19.0f) + (flowTime * 0.42f),
            (plumeFraction * 12.1f) - (flowTime * 0.26f),
            (localVerticalFraction * 1.6f) - (flowTime * 1.1f)
        );

    float bulkNoise = FractalNoise(bulkNoiseSamplePoint);
    float plumeNoise = FractalNoise(plumeNoiseSamplePoint);
    float detailNoise = FractalNoise(detailNoiseSamplePoint);
    float2 puffSamplePoint = float2(
        centeredUv.x + horizontalDrift + ((plumeNoise - 0.5f) * 0.18f),
        (centeredUv.y * verticalStretch) + ((detailNoise - 0.5f) * 0.14f)
    );
    float puffDistance = length(puffSamplePoint * float2(0.92f, 1.06f));
    float edgeNoise = ((bulkNoise * 0.55f) + (plumeNoise * 0.35f) + (detailNoise * 0.10f)) - 0.5f;
    float noisyDistance = puffDistance - (edgeNoise * 0.18f);
    float softPuffMask = 1.0f - smoothstep(0.22f, 1.04f, noisyDistance);
    float denseCoreMask = 1.0f - smoothstep(0.04f, 0.70f, noisyDistance);
    float verticalSoftening = 1.0f - smoothstep(0.58f, 1.06f, abs(centeredUv.y) * 0.92f);
    float topFade = 1.0f - smoothstep(0.92f, 1.0f, plumeFraction);
    float riseFade = smoothstep(0.0f, 0.05f, plumeFraction);

    float density = (bulkNoise * 0.38f) + (plumeNoise * 0.30f) + (detailNoise * 0.10f);
    density += denseCoreMask * 0.18f;
    density *= lerp(1.00f, 1.08f, plumeFraction);

    float alpha = intensity * softPuffMask * verticalSoftening * saturate((density * 1.28f) - 0.10f);
    alpha *= riseFade * topFade;
    alpha *= lerp(1.00f, 0.88f, plumeFraction);
    alpha *= 0.99f + (sin((someTime * 0.72f) + (plumeFraction * 6.4f)) * 0.015f);
    alpha = saturate(alpha);

    if (alpha <= 0.0002f)
    {
        clip(-1.0f);
    }

    float verticalBlend = saturate((plumeFraction * 0.90f) + (bulkNoise * 0.10f) - 0.02f);
    float coreHighlight = saturate((denseCoreMask * 0.85f) + (softPuffMask * 0.20f));
    float outerShadow = saturate((1.0f - softPuffMask) * 0.70f);
    float detailHighlight = saturate((softPuffMask * 0.42f) + (detailNoise * 0.10f));

    float3 particleColor = lerp(
        ParticleBaseColor.rgb,
        ParticleTopColor.rgb,
        verticalBlend
    );
    particleColor *= lerp(0.72f, 1.0f, 1.0f - outerShadow);
    particleColor *= lerp(0.90f, 1.14f, coreHighlight);
    particleColor *= lerp(0.92f, 1.08f, detailHighlight);
    return float4(particleColor, alpha);
}

technique Basic
{
    pass P0
    {
        VertexShader = compile vs_6_0 VSMain();
        PixelShader = compile ps_6_0 PSMain();
    }
}
