Shader "DontBoomMe/UI/CartoonFuseBurn"
{
    Properties
    {
        [PerRendererData] _MainTex ("麻绳贴图", 2D) = "white" {}
        _Color ("整体染色", Color) = (1, 1, 1, 1)
        _Progress ("剩余引线进度", Range(0, 1)) = 1.0
        _CriticalFactor ("危急蓝火插值", Range(0, 1)) = 0.0
        _AshLength ("灰烬残留长度", Range(0.01, 0.25)) = 0.085
        _EmberWidth ("灼烧发光边宽度", Range(0.004, 0.08)) = 0.024
        _PixelGridX ("锯齿像素网格X", Float) = 140.0
        _PixelGridY ("锯齿像素网格Y", Float) = 18.0
        _NoiseAmp ("锯齿扰动幅度", Range(0.0, 0.06)) = 0.018
        _ScrollSpeed ("灼烧闪烁速度", Float) = 9.0
        [HDR] _NormalEmberColor ("常规灼烧边HDR色", Color) = (3.4, 1.05, 0.14, 1.0)
        [HDR] _CriticalEmberColor ("危急灼烧边HDR色", Color) = (0.35, 2.9, 4.2, 1.0)
        _AshColor ("炭化灰烬基色", Color) = (0.16, 0.16, 0.18, 1.0)
        _AshOutlineColor ("灰烬深炭黑边", Color) = (0.05, 0.05, 0.06, 1.0)

        // Unity UI Mask 兼容属性
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "CartoonFuseBurnPass"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                float _Progress;
                float _CriticalFactor;
                float _AshLength;
                float _EmberWidth;
                float _PixelGridX;
                float _PixelGridY;
                float _NoiseAmp;
                float _ScrollSpeed;
                half4 _NormalEmberColor;
                half4 _CriticalEmberColor;
                half4 _AshColor;
                half4 _AshOutlineColor;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color * _Color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv = input.uv;
                half4 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv) * input.color;

                // 若该像素在麻绳轮廓外，直接丢弃
                clip(texCol.a - 0.05h);

                // 像素化网格坐标，保证锯齿灼烧边与像素火焰风格一致
                float2 pixCoord = float2(floor(uv.x * _PixelGridX), floor(uv.y * _PixelGridY));
                float timeStep = floor(_Time.y * _ScrollSpeed);
                float edgeNoise = (Hash21(float2(pixCoord.y, timeStep * 0.37)) - 0.5) * 2.0 * _NoiseAmp;
                float staticJagged = (Hash21(float2(pixCoord.y * 1.7, 7.13)) - 0.5) * 1.4 * _NoiseAmp;
                float burnPoint = _Progress + edgeNoise + staticJagged;

                // d < 0：未燃烧麻绳；0 <= d <= _AshLength：炭化灰烬残留带；d > _AshLength：完全燃尽消失
                float d = uv.x - burnPoint;

                // 当进度几乎为 0 时直接燃尽
                if (_Progress <= 0.002)
                {
                    discard;
                }

                // 1. 燃尽区域直接裁剪
                if (d > _AshLength)
                {
                    discard;
                }

                // 2. 灰烬残留带（燃烧点后方：炭化深灰 + 锯齿颗粒溶解）
                if (d > 0.0)
                {
                    float ashRatio = saturate(d / max(_AshLength, 0.001));
                    float dissolveCell = Hash21(pixCoord + float2(11.3, 3.7));
                    // 前 30% 保留完整炭化绳体，后 70% 随距离与上下边缘加速像素锯齿剥落
                    float dissolveThreshold = saturate((ashRatio - 0.25) / 0.75);
                    float edgeBias = abs(uv.y - 0.5) * 0.65;
                    if (dissolveCell < dissolveThreshold * 1.18 + edgeBias * dissolveThreshold)
                    {
                        discard;
                    }

                    // 保留卡通粗黑描边特征：暗像素转为深炭黑，亮像素转为炭灰
                    float lum = dot(texCol.rgb, half3(0.299h, 0.587h, 0.114h));
                    half3 ashRgb = lerp(_AshOutlineColor.rgb, _AshColor.rgb, smoothstep(0.10, 0.45, lum));

                    // 紧贴燃烧前沿的灰烬仍带微弱余烬红/蓝微光
                    half3 emberCol = lerp(_NormalEmberColor.rgb, _CriticalEmberColor.rgb, (half)_CriticalFactor);
                    float afterGlow = saturate(1.0 - ashRatio * 3.4);
                    ashRgb += emberCol * (half)(afterGlow * 0.55);

                    return half4(ashRgb, texCol.a * (half)saturate(1.1 - ashRatio * 0.6));
                }

                // 3. 未燃烧麻绳 + 燃烧边界炽热锯齿发光边
                half3 finalRgb = texCol.rgb;
                float distToEdge = -d; // >= 0
                if (distToEdge < _EmberWidth)
                {
                    float emberT = saturate(1.0 - distToEdge / max(_EmberWidth, 0.001));
                    float pulse = 0.85 + 0.15 * sin(_Time.y * (_ScrollSpeed * 2.2) + pixCoord.y * 1.3);
                    half3 emberCol = lerp(_NormalEmberColor.rgb, _CriticalEmberColor.rgb, (half)_CriticalFactor);

                    // 靠近边界先焦黑过渡再爆发高亮度 HDR 灼烧边
                    float charBand = smoothstep(0.0, 0.45, emberT);
                    finalRgb = lerp(finalRgb, half3(0.10h, 0.07h, 0.06h), (half)(charBand * 0.75));
                    float hotCore = smoothstep(0.35, 1.0, emberT);
                    finalRgb = lerp(finalRgb, emberCol * (half)pulse, (half)hotCore);
                }

                return half4(finalRgb, texCol.a);
            }
            ENDHLSL
        }
    }
}
