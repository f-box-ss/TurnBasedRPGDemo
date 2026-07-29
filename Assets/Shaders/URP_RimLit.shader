Shader "Custom/URP_RimLit"
{
    Properties
    {
        // 基础贴图
        [MainTexture] _BaseMap ("Albedo", 2D) = "white" {}
        [MainColor]  _BaseColor ("Color", Color) = (1, 1, 1, 1)

        // 光滑度 / 金属度
        [Toggle(_GLOSSYREFLECTIONS_OFF)] _GlossyReflections ("Glossy Reflections", Float) = 1
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _Metallic ("Metallic", Range(0, 1)) = 0

        // 法线贴图
        [Toggle(_NORMALMAP)] _NormalMapToggle ("Use Normal Map", Float) = 0
        [NoScaleOffset] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1

        // 自发光贴图（可以和 Rim 共存）
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        [NoScaleOffset] _EmissionMap ("Emission Map", 2D) = "white" {}

        // =============================================
        // Rim Light（边缘光）参数
        // =============================================
        [HDR] _RimColor ("Rim Color", Color) = (1, 0.85, 0, 1)
        _RimPower ("Rim Power", Range(0.1, 8)) = 3
        _RimIntensity ("Rim Intensity", Range(0, 5)) = 1

        // 裁剪
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Alpha Clipping", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5

        // 表面类型（不透明 / 透明）
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2

        // 接收阴影
        [Toggle(_RECEIVE_SHADOWS_OFF)] _ReceiveShadows ("Receive Shadows", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }

        LOD 300

        // =============================================
        // Pass 1: Forward Lit（主光照 + Rim Light）
        // =============================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0

            // Shader 变体关键字
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _GLOSSYREFLECTIONS_OFF
            #pragma shader_feature_local _RECEIVE_SHADOWS_OFF

            // 主光照 + 额外灯光
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #pragma multi_compile_fog

            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // 顶点输入
            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL;
                float4 tangentOS    : TANGENT;
                float2 uv           : TEXCOORD0;
            };

            // 顶点→片元
            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv           : TEXCOORD0;
                float3 positionWS   : TEXCOORD1;
                float3 normalWS     : TEXCOORD2;
                float3 viewDirWS    : TEXCOORD3;
                #if defined(_NORMALMAP)
                    float4 tangentWS : TEXCOORD4;
                #endif
                #if defined(REQUIRES_WORLD_SPACE_POS_INTERPOLATOR)
                    float3 posWS     : TEXCOORD5;
                #endif
                half4  shadowCoord  : TEXCOORD6;
                half   fogFactor    : TEXCOORD7;
            };

            // 贴图采样器
            TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);        SAMPLER(sampler_BumpMap);
            TEXTURE2D(_EmissionMap);    SAMPLER(sampler_EmissionMap);

            // Material 常量缓冲区（SRP Batcher 友好）
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BumpMap_ST;
                float4 _BaseColor;
                float4 _EmissionColor;
                float4 _RimColor;
                float  _Smoothness;
                float  _Metallic;
                float  _BumpScale;
                float  _RimPower;
                float  _RimIntensity;
                float  _Cutoff;
            CBUFFER_END

            // =============================================
            // 顶点着色器
            // =============================================
            Varyings LitPassVertex(Attributes input)
            {
                Varyings output = (Varyings)0;

                // 世界空间变换
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs   norInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.uv         = TRANSFORM_TEX(input.uv, _BaseMap);

                output.normalWS   = norInputs.normalWS;
                output.viewDirWS  = GetWorldSpaceViewDir(posInputs.positionWS);

                #if defined(_NORMALMAP)
                    output.tangentWS = float4(norInputs.tangentWS, input.tangentOS.w);
                #endif

                output.shadowCoord = TransformWorldToShadowCoord(posInputs.positionWS);
                output.fogFactor   = ComputeFogFactor(posInputs.positionCS.z);

                return output;
            }

            // =============================================
            // 片元着色器
            // =============================================
            float4 LitPassFragment(Varyings input) : SV_Target
            {
                // --- 法线 ---
                float3 normalWS = normalize(input.normalWS);

                #if defined(_NORMALMAP)
                    float3 tangentNormal = UnpackNormalScale(
                        SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                    float3x3 TBN = CreateTangentToWorld(normalWS, input.tangentWS.xyz, input.tangentWS.w);
                    normalWS = normalize(TransformTangentToWorld(tangentNormal, TBN));
                #endif

                // --- 基础色 ---
                float4 baseMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                float3 albedo  = baseMap.rgb * _BaseColor.rgb;
                float  alpha   = baseMap.a  * _BaseColor.a;

                #if defined(_ALPHATEST_ON)
                    clip(alpha - _Cutoff);
                #endif

                // --- 自发光贴图 ---
                float3 emission = _EmissionColor.rgb * SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;

                // --- PBR 参数 ---
                float metallic  = _Metallic;
                float smoothness = _Smoothness;

                // --- 构建 InputData（URP PBR 标准输入） ---
                float3 viewDirWS = SafeNormalize(input.viewDirWS);
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = input.shadowCoord;
                inputData.fogCoord = input.fogFactor;
                inputData.vertexLighting = half3(0, 0, 0);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                // --- URP 标准 PBR 光照（自动处理主光 + 附加光 + 环境） ---
                float3 litColor = UniversalFragmentPBR(
                    inputData, albedo, metallic, /* specular */ half3(0, 0, 0),
                    smoothness, /* occlusion */ 1.0, emission, alpha).rgb;

                // =============================================
                // Rim Light（菲涅尔边缘光） —— 核心功能
                // =============================================
                float rim = 1.0 - saturate(dot(viewDirWS, normalWS));
                rim = pow(rim, _RimPower);
                float3 rimContribution = rim * _RimIntensity * _RimColor.rgb;

                // =============================================
                // 最终颜色（litColor 已包含主光 + 附加光 + 环境光 + 自发光）
                // =============================================
                float3 finalColor = litColor + rimContribution;

                // 雾
                finalColor = MixFog(finalColor, input.fogFactor);

                return float4(finalColor, alpha);
            }
            ENDHLSL
        }

        // =============================================
        // Pass 2: Shadow Caster
        // =============================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma shader_feature_local _ALPHATEST_ON

            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            float3 _LightDirection;
            float  _Cutoff;

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;

            Varyings ShadowPassVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS   = TransformObjectToWorldNormal(input.normalOS);

                output.positionCS = TransformWorldToHClip(
                    ApplyShadowBias(positionWS, normalWS, _LightDirection));

                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 ShadowPassFragment(Varyings input) : SV_TARGET
            {
                #if defined(_ALPHATEST_ON)
                    float alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        // =============================================
        // Pass 3: Depth Only
        // =============================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma shader_feature_local _ALPHATEST_ON

            #pragma vertex DepthPassVertex
            #pragma fragment DepthPassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            float _Cutoff;
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            float4 _BaseMap_ST;
            float4 _BaseColor;

            Varyings DepthPassVertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv         = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 DepthPassFragment(Varyings input) : SV_TARGET
            {
                #if defined(_ALPHATEST_ON)
                    float alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
