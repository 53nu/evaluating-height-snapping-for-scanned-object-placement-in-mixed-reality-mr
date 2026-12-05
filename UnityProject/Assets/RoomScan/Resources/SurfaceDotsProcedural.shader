Shader "RoomScan/SurfaceDotsProcedural"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:Setup
            #include "UnityCG.cginc"
            struct Surfel { float4 positionRadius; float4 normal; float4 color; };
            StructuredBuffer<Surfel> _Surfels;
            float4x4 _AnalysisView, _MapToWorld;
            float _FB;
            int _DisplayMode;
            void Setup() {}
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; float z:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                uint id=0;
                #if defined(UNITY_PROCEDURAL_INSTANCING_ENABLED)
                    id=unity_InstanceID;
                #endif
                Surfel p=_Surfels[id]; float3 n=normalize(mul((float3x3)_MapToWorld,p.normal.xyz));
                float3 a=normalize(cross(n,abs(n.y)<.9?float3(0,1,0):float3(1,0,0)));
                float3 b=cross(n,a);
                float3 world=mul(_MapToWorld,float4(p.positionRadius.xyz,1)).xyz+(a*v.vertex.x+b*v.vertex.y)*p.positionRadius.w;
                o.vertex=mul(UNITY_MATRIX_VP,float4(world,1)); o.uv=v.uv; o.color=p.color;
                o.z=-mul(_AnalysisView,float4(world,1)).z; return o;
            }
            float4 frag(v2f i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                clip(1-dot(i.uv,i.uv));
                if(_DisplayMode<=1) return float4(i.color.rgb,1);
                float d=_FB/max(i.z,.2);
                float closeness=_DisplayMode==2?1-saturate((i.z-.25)/5.75):saturate((d-_FB/6)/(_FB/.5-_FB/6));
                float3 nearColour=float3(1,.34,.18),middleColour=float3(.08,.85,.7),farColour=float3(.12,.28,1);
                return float4(closeness<.5?lerp(farColour,middleColour,closeness*2):lerp(middleColour,nearColour,(closeness-.5)*2),1);
            }
            ENDCG
        }
    }
}
