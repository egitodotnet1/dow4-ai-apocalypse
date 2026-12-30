using System;

namespace Princeps.Field;

public static class Support
{
    public static bool Infantry(string identifier)=>identifier is
        "unit_am_conscripts" or "unit_am_guardsmen" or "unit_am_guardsmen_specialweapons" or
        "unit_am_kasrkin" or "unit_am_stormtrooper" or "unit_am_mx_intercessors" or
        "unit_am_mx_assault_intercessors" or "unit_imp_guardsman_lasgun_default" or
        "unit_imp_guardsman_shocktroop-lasgun";

    public static bool Available(int friend,int pilot,bool owned,bool alive,bool vehicle,bool idle,bool orders,
        bool engaged,float distance,float now,float next,bool following=false)
    {
        return friend>0 && pilot>0 && friend!=pilot && owned && alive && !vehicle && idle && !orders && !engaged &&
            float.IsFinite(distance+now+next) && distance>=0 && distance<=(following?Escort.Limit:EscortRadius) && now>=next;
    }
    public static bool Close(float distance,out float advance)
    {
        advance=0;
        if(!float.IsFinite(distance) || distance<15 || distance>31) return false;
        advance=Math.Min(18,distance-8);
        return true;
    }
    // A nearby escort can see and move to a revealed point beyond the boarding/escort radius.
    // The visible point can be at the front of the patrol while the escort
    // is behind the player's shoulder. Include the full legal escort interval.
    public const float NearbyPoint=64,PointRoute=74,EscortRadius=31;
    public static bool Objective(bool seen,bool neutral,bool free,bool allowed,float walking,float home,float lead)
    {
        return seen && neutral && free && allowed && float.IsFinite(walking+home+lead) &&
               walking>=0 && home>=0 && lead>=0 && Math.Min(home,lead)<=NearbyPoint &&
               walking<=Math.Max(PointRoute,Math.Min(home,lead)+EscortRadius);
    }
    public static bool Threat(float home,float pilot,out bool defend,out float score)
    {
        defend=home<=21;
        score=defend?home*.5f:pilot+12;
        return float.IsFinite(home+pilot) && home>=0 && pilot>=0 && (defend || pilot<=17);
    }
}
