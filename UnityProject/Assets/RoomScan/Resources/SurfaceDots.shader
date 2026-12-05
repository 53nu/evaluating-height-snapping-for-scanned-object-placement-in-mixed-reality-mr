Shader "RoomScan/SurfaceDots"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float4x4 _AnalysisView;
            float _FB;
            int _DisplayMode;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; fixed4 color:COLOR; float z:TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(v2f,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color;
                o.z=-mul(_AnalysisView,mul(unity_ObjectToWorld,v.vertex)).z; return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r=dot(i.uv,i.uv); clip(1-r);
                if(_DisplayMode==0) return fixed4(i.color.rgb*(.65+.35*exp(-2*r)),1);
                if(_DisplayMode==1) return fixed4(i.color.rgb,1);
                float d=_FB/max(i.z,.2);
                float closeness=_DisplayMode==2 ? 1-saturate((i.z-.25)/5.75) :
                    saturate((d-_FB/6)/(_FB/.5-_FB/6));
                float3 nearColor=float3(1,.34,.18), middleColor=float3(.08,.85,.7), farColor=float3(.12,.28,1);
                float3 colour=closeness<.5 ? lerp(farColor,middleColor,closeness*2) :
                    lerp(middleColor,nearColor,(closeness-.5)*2);
                return fixed4(colour,1);
            }
            ENDCG
        }
    }
}
