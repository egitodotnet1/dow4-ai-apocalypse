using System;
using UnityEngine;
namespace AIATitans;

// A frustum check can discard empty shots. It cannot certify pixels, occlusion
// or colour. The operator must compare the captured images with the log.
internal static class Evidence
{
    static bool Project(Vector3 point,out Vector3 uv)
    {
        uv=default;
        try
        {
            var cam=Camera.main;
            if(!cam)return false;
            uv=cam.WorldToViewportPoint(point);
            return float.IsFinite(uv.sqrMagnitude) && uv.z>=cam.nearClipPlane && uv.z<=cam.farClipPlane;
        }
        catch{return false;}
    }
    static bool Inside(Vector3 v)=>v.x>.02f && v.y>.02f && v.x<.98f && v.y<.98f;
    internal static bool InFrame(Vector3 point)=>Project(point,out var uv) && Inside(uv);
    internal static bool InFrame(Vector3 point,out string value)
    {
        bool valid=Project(point,out var uv);
        bool visible=valid && Inside(uv);
        value=valid ? FormattableString.Invariant($"{(visible?"inside":"edge-or-out")},{uv.x:F4},{uv.y:F4}") : "unknown-or-behind";
        return visible;
    }
}

