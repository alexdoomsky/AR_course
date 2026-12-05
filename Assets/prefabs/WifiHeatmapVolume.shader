Shader "WifiMapping/HeatmapVolume"
{
    // Рисуется на единичном кубе (Unity Cube), растянутом на bounding box комнаты.
    // R-канал 3D-текстуры: нормализованное значение сигнала (0 = худший, 1 = лучший).
    // G-канал: маска "внутри полигона комнаты".
    Properties
    {
        [NoScaleOffset] _Volume ("Volume (R = value, G = inside room)", 3D) = "" {}
        [NoScaleOffset] _Ramp ("Color Ramp", 2D) = "white" {}

        _Density ("Density", Range(0.1, 20)) = 5
        _Steps ("Steps", Range(8, 96)) = 40

        _ValueMin ("Show From (0-1)", Range(0, 1)) = 0
        _ValueMax ("Show To (0-1)", Range(0, 1)) = 1
        _Softness ("Threshold Softness", Range(0.001, 0.3)) = 0.05

        _ClipHeight ("Clip Height (0-1)", Range(0.01, 1)) = 1
        [Toggle] _SliceMode ("Slice Mode", Float) = 0
        _SliceAlpha ("Slice Alpha", Range(0, 1)) = 0.75
        _ContourCount ("Contour Count", Range(0, 20)) = 0

        [Toggle(_USE_SCENE_DEPTH)] _UseSceneDepth ("Use Scene Depth (needs URP Depth Texture)", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "HeatmapVolume"
            Tags { "LightMode" = "UniversalForward" }

            // Premultiplied alpha.
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            // Камера обычно внутри комнаты, поэтому рисуем задние грани куба.
            Cull Front

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _USE_SCENE_DEPTH

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #if defined(_USE_SCENE_DEPTH)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #endif

            #define MAX_STEPS 96

            TEXTURE3D(_Volume);
            SAMPLER(sampler_Volume);
            TEXTURE2D(_Ramp);
            SAMPLER(sampler_Ramp);

            CBUFFER_START(UnityPerMaterial)
                float _Density;
                float _Steps;
                float _ValueMin;
                float _ValueMax;
                float _Softness;
                float _ClipHeight;
                float _SliceMode;
                float _SliceAlpha;
                float _ContourCount;
                float _UseSceneDepth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                return OUT;
            }

            float HeatmapNoise(float2 pixel)
            {
                // Interleaved gradient noise: убирает полосы от шагов луча.
                return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
            }

            // Окно значений: показываем только то, что лежит между _ValueMin и _ValueMax.
            float ValueWindow(float v)
            {
                float lower = smoothstep(_ValueMin - _Softness, _ValueMin, v);
                float upper = 1.0 - smoothstep(_ValueMax, _ValueMax + _Softness, v);
                return lower * upper;
            }

            float RoomMask(float g)
            {
                return smoothstep(0.35, 0.65, g);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 camWS = GetCameraPositionWS();
                float3 rdWS = normalize(IN.positionWS - camWS);

                // Луч в объектном пространстве куба: [-0.5, 0.5]^3.
                // Параметр t остаётся в метрах, т.к. rdWS единичный, а преобразование линейное.
                float3 ro = TransformWorldToObject(camWS);
                float3 rd = TransformWorldToObjectDir(rdWS, false);

                float3 boxMin = float3(-0.5, -0.5, -0.5);
                float3 boxMax = float3(0.5, -0.5 + _ClipHeight, 0.5);

                float3 invRd = 1.0 / (rd + float3(1e-8, 1e-8, 1e-8));
                float3 t0 = (boxMin - ro) * invRd;
                float3 t1 = (boxMax - ro) * invRd;
                float3 tSmall = min(t0, t1);
                float3 tLarge = max(t0, t1);

                float tNear = max(max(tSmall.x, tSmall.y), tSmall.z);
                float tFar = min(min(tLarge.x, tLarge.y), tLarge.z);
                tNear = max(tNear, 0.0);

                #if defined(_USE_SCENE_DEPTH)
                {
                    // Обрезаем луч по глубине виртуальной геометрии (маркеры и т.п.).
                    float2 suv = GetNormalizedScreenSpaceUV(IN.positionCS);
                    float sceneEye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    float3 camForward = -UNITY_MATRIX_V[2].xyz;
                    float tScene = sceneEye / max(dot(rdWS, camForward), 1e-4);
                    tFar = min(tFar, tScene);
                }
                #endif

                if (tFar <= tNear)
                    return half4(0, 0, 0, 0);

                // ---------- Режим горизонтального среза ----------
                if (_SliceMode > 0.5)
                {
                    float tS = (boxMax.y - ro.y) * invRd.y;

                    if (tS < tNear - 1e-3 || tS > tFar + 1e-3)
                        return half4(0, 0, 0, 0);

                    float3 uvwS = saturate(ro + rd * tS + 0.5);
                    float2 vs = SAMPLE_TEXTURE3D_LOD(_Volume, sampler_Volume, uvwS, 0).rg;

                    float aS = RoomMask(vs.g) * ValueWindow(vs.r) * _SliceAlpha;
                    float3 cS = SAMPLE_TEXTURE2D_LOD(_Ramp, sampler_Ramp, float2(vs.r, 0.5), 0).rgb;

                    if (_ContourCount > 0.5)
                    {
                        float f = frac(vs.r * _ContourCount);
                        float d = min(f, 1.0 - f);
                        float contourLine = 1.0 - smoothstep(0.0, 0.06, d);
                        cS = lerp(cS, float3(0, 0, 0), contourLine * 0.6);
                    }

                    return half4(cS * aS, aS);
                }

                // ---------- Объёмный рендер ----------
                int steps = (int)clamp(_Steps, 4.0, (float)MAX_STEPS);
                float dt = (tFar - tNear) / steps;
                float jitter = HeatmapNoise(IN.positionCS.xy);

                float3 accColor = float3(0, 0, 0);
                float accAlpha = 0.0;

                [loop]
                for (int i = 0; i < MAX_STEPS; i++)
                {
                    if (i >= steps)
                        break;

                    float t = tNear + (i + jitter) * dt;
                    float3 uvw = ro + rd * t + 0.5;

                    float2 v = SAMPLE_TEXTURE3D_LOD(_Volume, sampler_Volume, uvw, 0).rg;

                    float weight = RoomMask(v.g) * ValueWindow(v.r);

                    if (weight > 0.001)
                    {
                        float3 col = SAMPLE_TEXTURE2D_LOD(_Ramp, sampler_Ramp, float2(v.r, 0.5), 0).rgb;

                        float a = 1.0 - exp(-_Density * weight * dt);

                        accColor += (1.0 - accAlpha) * a * col;
                        accAlpha += (1.0 - accAlpha) * a;

                        if (accAlpha > 0.97)
                            break;
                    }
                }

                return half4(accColor, accAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
