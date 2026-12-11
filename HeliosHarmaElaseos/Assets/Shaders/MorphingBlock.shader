Shader "Custom/MorphingBlock"
{
    Properties
    {
        _MainTex ("Base Texture", 2D) = "white" {}
        _Color ("Base Color", Color) = (1, 1, 1, 1)
        _TopLeft ("Top Left Corner", Vector) = (0, 0 ,0 ,0)
        _TopRight ("Top Right Corner", Vector) = (0, 0 ,0 ,0)
        _BottomLeft ("Bottom Left Corner", Vector) = (0, 0 ,0 ,0)
        _BottomRight ("Bottom Right Corner", Vector) = (0, 0 ,0 ,0)

        // テクスチャ制御用（スクリプトから動的に変更する用）
        _MainTex_ST_Override ("UV ST Override", Vector) = (1, 1, 0, 0)

        // 輪郭線用のプロパティを追加
        _OutlineColor ("Outline Color", Color) = (0, 0, 0, 1)
        _OutlineWidth ("Outline Width", Float) = 0.0 // 0なら輪郭線なし

        // ノーマルマップ（アトラス化想定）
        _NormalMap ("Normal Map", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Float) = 1.0
        _NormalMap_ST_Override ("Normal Map UV ST Override", Vector) = (1, 1, 0, 0)

        // ハイトマップ（パラレックスマッピング用、アトラス化想定）
        _HeightMap ("Height Map", 2D) = "white" {}
        _HeightScale ("Height Scale", Float) = 0.02
        _HeightMap_ST_Override ("Height Map UV ST Override", Vector) = (1, 1, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 100

        // ------------------------------------------------------------
        // パス1：輪郭線を描画するパス (背面を膨らませて描く)
        // ------------------------------------------------------------
        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" } // URPのUnlitやシャドウプレパス以外のタイミング
            Cull Front // 前面をカリング（裏面だけを描画して、元のモデルより後ろに隠す）

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float3 normalOS     : NORMAL; // 法線情報を追加
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _TopLeft)
                UNITY_DEFINE_INSTANCED_PROP(float4, _TopRight)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BottomLeft)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BottomRight)
                UNITY_DEFINE_INSTANCED_PROP(float4, _OutlineColor)
                UNITY_DEFINE_INSTANCED_PROP(float, _OutlineWidth)
            UNITY_INSTANCING_BUFFER_END(Props)

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float4 topLeft     = UNITY_ACCESS_INSTANCED_PROP(Props, _TopLeft);
                float4 topRight    = UNITY_ACCESS_INSTANCED_PROP(Props, _TopRight);
                float4 bottomLeft  = UNITY_ACCESS_INSTANCED_PROP(Props, _BottomLeft);
                float4 bottomRight = UNITY_ACCESS_INSTANCED_PROP(Props, _BottomRight);
                float outlineWidth = UNITY_ACCESS_INSTANCED_PROP(Props, _OutlineWidth);

                // 元のモデルの座標（ローカル空間）
                float3 localPos = input.positionOS.xyz + 0.5; // Cubeの元の座標は -0.5 ～ 0.5 の範囲なので、0.0 ～ 1.0 に変換

                // 2. ローカル座標系の中でバイリニア補間を行う
                float tx = localPos.x;
                float ty = localPos.y;

                float3 bottom = lerp(bottomLeft, bottomRight, tx);
                float3 top    = lerp(topLeft, topRight, tx);

                // オブジェクトの中心からの相対的な位置(ローカル座標)が求まる
                float3 targetPos = lerp(bottom, top, ty);
                targetPos.z = input.positionOS.z * 0.5; // z座標は元のCubeの高さを維持

                // 新しいローカル座標を反映
                float4 targetLocalPos = float4(targetPos, 1.0);

                // 2. 変形後の形状に対して、法線（外側を向くベクトル）方向に少し膨らませる
                // ※簡易的に元の法線を使用。変形による法線の歪みが気になる場合はここで調整可能
                targetLocalPos.xy += input.normalOS.xy * outlineWidth;

                float zsign = outlineWidth > 0.1 ? 1.0 : -1.0;
                output.positionCS = TransformObjectToHClip(targetLocalPos);
                output.positionCS.z += 0.001 * zsign; // Z-fightingを避けるために少しだけ後ろに出す
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                // 輪郭線の単色を返す
                return UNITY_ACCESS_INSTANCED_PROP(Props, _OutlineColor);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------
        // パス2：通常のブロック描画パス（ライティング＋ノーマル＋パラレックス）
        // ------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing // GPUインスタンシングを有効化
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS   : POSITION;
                float2 uv           : TEXCOORD0;
                float3 normalOS     : NORMAL;
                float4 tangentOS    : TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS   : SV_POSITION;
                float2 uv           : TEXCOORD0; // 生のUV（ST変換前）をフラグメントに渡す
                float3 normalWS     : TEXCOORD1;
                float3 tangentWS    : TEXCOORD2;
                float3 bitangentWS  : TEXCOORD3;
                float3 positionWS   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // テクスチャサンプラーの宣言
            Texture2D _MainTex;
            SamplerState sampler_MainTex;
            Texture2D _NormalMap;
            SamplerState sampler_NormalMap;
            Texture2D _HeightMap;
            SamplerState sampler_HeightMap;

            // グローバルプロパティ（全インスタンス共通）
            float _NormalStrength;
            float _HeightScale;

            // インスタンシングごとにユニークに変えられるプロパティの定義
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Color)
                UNITY_DEFINE_INSTANCED_PROP(float4, _TopLeft)
                UNITY_DEFINE_INSTANCED_PROP(float4, _TopRight)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BottomLeft)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BottomRight)
                UNITY_DEFINE_INSTANCED_PROP(float4, _MainTex_ST_Override)   // メインテクスチャのアトラスUV
                UNITY_DEFINE_INSTANCED_PROP(float4, _NormalMap_ST_Override)  // ノーマルマップのアトラスUV
                UNITY_DEFINE_INSTANCED_PROP(float4, _HeightMap_ST_Override)  // ハイトマップのアトラスUV
            UNITY_INSTANCING_BUFFER_END(Props)

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                // インスタンシングバッファから現在のオブジェクトのパラメータを取得
                float4 topLeft     = UNITY_ACCESS_INSTANCED_PROP(Props, _TopLeft);
                float4 topRight    = UNITY_ACCESS_INSTANCED_PROP(Props, _TopRight);
                float4 bottomLeft  = UNITY_ACCESS_INSTANCED_PROP(Props, _BottomLeft);
                float4 bottomRight = UNITY_ACCESS_INSTANCED_PROP(Props, _BottomRight);

                // 元のモデルの座標（ローカル空間）
                float3 localPos = input.positionOS.xyz + 0.5; // Cubeの元の座標は -0.5 ～ 0.5 の範囲なので、0.0 ～ 1.0 に変換

                // ローカル座標系の中でバイリニア補間を行う
                float tx = localPos.x;
                float ty = localPos.y;

                float3 bottom = lerp(bottomLeft.xyz, bottomRight.xyz, tx);
                float3 top    = lerp(topLeft.xyz, topRight.xyz, tx);

                // オブジェクトの中心からの相対的な位置(ローカル座標)が求まる
                float3 targetPos = lerp(bottom, top, ty);
                targetPos.z = input.positionOS.z * 0.5; // z座標は元のCubeの高さを維持

                // 新しいローカル座標を反映
                float4 targetLocalPos = float4(targetPos, 1.0);

                // 変形したローカル座標をクリップ空間・ワールド空間に変換
                output.positionCS = TransformObjectToHClip(targetLocalPos);
                output.positionWS = TransformObjectToWorld(targetLocalPos.xyz);

                // 法線・タンジェントをワールド空間に変換
                // ※変形前のオブジェクト空間の向きを使用（バイリニア変形の近似）
                output.normalWS    = TransformObjectToWorldNormal(input.normalOS);
                output.tangentWS   = TransformObjectToWorldDir(input.tangentOS.xyz);
                // bitangent の向きは tangentOS.w（+1 or -1）でハンドネスを反映
                output.bitangentWS = cross(output.normalWS, output.tangentWS) * input.tangentOS.w;

                // 生のUVをそのまま渡す（パラレックスオフセット適用後にST変換するため）
                output.uv = input.uv;

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                // インスタンスごとのアトラスUVパラメータを取得
                float4 uvST_Main   = UNITY_ACCESS_INSTANCED_PROP(Props, _MainTex_ST_Override);
                float4 uvST_Normal = UNITY_ACCESS_INSTANCED_PROP(Props, _NormalMap_ST_Override);
                float4 uvST_Height = UNITY_ACCESS_INSTANCED_PROP(Props, _HeightMap_ST_Override);

                // --- TBN 行列の構築（タンジェント空間 ↔ ワールド空間の変換に使用）---
                // HLSL の float3x3(T,B,N) は行ベクトルが並ぶ行列。
                // mul(TBN, v) = [T·v, B·v, N·v] → ワールド空間 → タンジェント空間
                // mul(v, TBN) = v.x*T + v.y*B + v.z*N → タンジェント空間 → ワールド空間
                float3 N = normalize(input.normalWS);
                float3 T = normalize(input.tangentWS);
                float3 B = normalize(input.bitangentWS);
                float3x3 TBN = float3x3(T, B, N);

                // ワールド空間の視点方向をタンジェント空間に変換（パラレックス計算用）
                float3 viewDirWS = GetWorldSpaceViewDir(input.positionWS);
                float3 viewDirTS = normalize(mul(TBN, viewDirWS));

                // --- パラレックスマッピング ---
                // 1. ハイトマップを元のUVでサンプリング
                float2 heightUV = input.uv * uvST_Height.xy + uvST_Height.zw;
                float height = _HeightMap.Sample(sampler_HeightMap, heightUV).r;
                // 2. 視点方向（タンジェント空間）XYで生のUVをオフセット
                //    viewDirTS.z が小さいほど斜めから見ているのでオフセットが大きくなる
                float2 parallaxOffset = (viewDirTS.xy / (viewDirTS.z + 0.001)) * height * _HeightScale;
                float2 offsetUV = input.uv + parallaxOffset;

                // --- 各テクスチャのUVをアトラスST変換して確定 ---
                float2 baseUV   = offsetUV * uvST_Main.xy   + uvST_Main.zw;
                float2 normalUV = offsetUV * uvST_Normal.xy + uvST_Normal.zw;

                // --- ノーマルマップ ---
                // UnpackNormal でタンジェント空間の法線 [-1,1] に展開
                float3 normalTS = UnpackNormal(_NormalMap.Sample(sampler_NormalMap, normalUV));
                normalTS.xy *= _NormalStrength;
                normalTS = normalize(normalTS);
                // タンジェント空間法線をワールド空間に変換
                float3 finalNormalWS = normalize(mul(normalTS, TBN));

                // --- ベースカラー ---
                half4 texColor  = _MainTex.Sample(sampler_MainTex, baseUV);
                half4 baseColor = UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
                half3 albedo = texColor.rgb * baseColor.rgb;

                // --- URP ライティング ---
                // シャドウ座標を計算してメインライトを取得
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                // Lambert 拡散光
                float NdotL = saturate(dot(finalNormalWS, mainLight.direction));
                half3 diffuse = albedo * mainLight.color * NdotL * mainLight.shadowAttenuation;

                // 環境光（Spherical Harmonics）
                half3 ambient = albedo * SampleSH(finalNormalWS);

                half3 finalColor = diffuse + ambient;
                return half4(finalColor, texColor.a * baseColor.a);
            }
            ENDHLSL
        }
    }
}
