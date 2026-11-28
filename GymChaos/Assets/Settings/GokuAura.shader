Shader "GymChaos/GokuAura"
{
    Properties
    {
        _AuraBlend ("Aura Blend", Range(0, 1)) = 0
        _FlowTime ("Flow Time", Float) = 0
        _Gold ("Gold", Color) = (1, 0.83, 0.17, 1)
        _Yellow ("Yellow", Color) = (1, 0.98, 0.57, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+20" "RenderType" = "Transparent" }
        Pass
        {
            Name "GokuAura"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _AuraBlend;
                float _FlowTime;
                half4 _Gold;
                half4 _Yellow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 radialOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 layerHeight : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 radialWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float2 layerHeight : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                float angle = input.uv.x * 6.2831853;
                float layer = input.layerHeight.x;
                float height = input.layerHeight.y;
                float time = _FlowTime;
                float lift = smoothstep(0.04, 1.35, height);
                float wave = sin(angle * 3.0 + height * 8.0 - time * 7.2 + layer);
                float ripple = sin(angle * 7.0 - height * 13.0 + time * 11.4);
                float3 position = input.positionOS.xyz;
                position += input.radialOS * ((0.025 + lift * 0.053) * (wave + 0.32 * ripple));
                position.xz += lift * float2(sin(time * 4.6 - height * 5.2), cos(time * 4.1 - height * 6.0)) * 0.085;
                position.y += lift * (wave * 0.046 + ripple * 0.052);

                Varyings output;
                output.positionWS = TransformObjectToWorld(position);
                output.positionHCS = TransformWorldToHClip(output.positionWS);
                output.radialWS = TransformObjectToWorldNormal(input.radialOS);
                output.uv = input.uv;
                output.layerHeight = input.layerHeight;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float layer = input.layerHeight.x;
                float height = input.layerHeight.y;
                float angle = input.uv.x * 6.2831853;
                float time = _FlowTime;
                float swirl = 0.64 * sin(angle * 4.0 + height * 9.0 - time * 8.0 + layer);
                float stream = sin(angle * 17.0 + swirl - height * 3.4 + layer * 2.0);
                float emission = smoothstep(0.12, 0.88, stream);
                float sweep = sin(angle * 6.0 + height * 17.0 - time * 12.0);
                half streak = emission * lerp(0.62, 1.0, smoothstep(-0.9, 0.85, sweep));

                half facing = dot(normalize(input.radialWS), GetWorldSpaceNormalizeViewDir(input.positionWS));
                half rim = 1.0 - abs(facing);
                half front = smoothstep(0.02, 0.67, facing);
                half thickness = (0.065 + rim * 0.34 + streak * 0.15) * lerp(1.0, 0.48, front);
                half visibility = smoothstep(-0.03, 0.23, height) *
                    (1.0 - smoothstep(0.88, 1.0, input.uv.y));
                half nearFade = smoothstep(0.22, 0.92, distance(input.positionWS, GetCameraPositionWS()));
                half alpha = thickness * visibility * nearFade * _AuraBlend *
                    lerp(1.0, 0.75, layer * 0.5);
                half3 color = lerp(_Gold.rgb, _Yellow.rgb, saturate(streak * 0.85 + rim * 0.20));
                return half4(color * (1.19 + streak * 0.44) * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
