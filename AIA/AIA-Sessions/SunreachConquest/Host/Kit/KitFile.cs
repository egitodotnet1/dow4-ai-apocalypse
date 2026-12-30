using System.IO;
namespace Princeps.Sunreach;
internal static class KitFile
{
    internal static Stream Open(string name)=>name switch
    {
        "FlightDeck.vdk"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/FlightDeck.vdk"),"3276fad5aa948b4ddeaa920bf7b0606becce17df3ce499ecf984374ef858ac30"),
        "Helm.rig"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Helm.rig"),"6f30d93c8412add9999952945e7d423d5571b7a8c054a51af92d7652485b1bb7"),
        "AirMetal.pack"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/AirMetal.pack"),"0228a325a86bcc3b560318a49fc05488567f1a7ee84f479b8a17ae3022cda178"),
        "RailVolume.aia"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/RailVolume.aia"),"5e705446f2589bf7bf67374bdf4d19ce5f174020003ba867984d8904ffa1fc71"),
        "Thunder.sfx"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Thunder.sfx"),"f782268415e50053fa90163e7a592b683aed079d72f3ae78aa725c71ec8695c9"),
        "Thunderbolt.kit"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Thunderbolt.kit"),"012e748ffac2920d132d6c584b1fd0c1ad7120729029634bd14c9d1fb41e28b6"),
        "Descent.bin.z"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Descent.bin.z"),"ed2ca1372cc64854e5b3281e0363bc482ec993e1294b57819c5768affeb9b944"),
        "Rail.sfx"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Rail.sfx"),"5e565ebd3bb7d229acf0b53fcae097176b39bd8d40e68bbc95efa584cbb835a1"),
        "Strike.fx"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Strike.fx"),"b190de1da1fd479f944fc7f2dfc793f96c830aba72c8df1e56c6f5b4ffafc316"),
        "Ferry.paint"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Ferry.paint"),"46acf4c0ee5a831fca7e4bdbcb10aaae707ff52a5f8375fe6547fbf81571f270"),
        "Sunreach.hzn"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Sunreach.hzn"),"a09a09de40141a4d1860505346c507ab91df76852687747ba35eee1c72610594"),
        "Transit.sfx"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Transit.sfx"),"2922ecf1785ecdc4148a117382ba3048b8107407d9283e5dd03bacf1d8cf5401"),
        "Convection.dat"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Convection.dat"),"7bd6a2295c7f197a5cfd73aec2aea32442a1f77e4a702481039fefdf56c495aa"),
        "Baneblade.cut"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Baneblade.cut"),"5793ac04c16bce51f8595cb5b80d8f990314fa4514910b37cb6ef82ada430462"),
        "KillBursta.cut"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/KillBursta.cut"),"5b1223dc5894b28a0ad61ae22db8799ede112afab67b5333dd2b13069d2cb181"),
        "Warkopta.kit"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Warkopta.kit"),"e6bcd493d80b9b42a567d5909e904a61f93737a817ec3f50fd89af3870b02a1c"),
        "Deffkopta.kit"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Deffkopta.kit"),"4033f9672a0fa6fd2c569781c2f1dea1d508bdf355c4c4149b41b06f21ac5b9e"),
        "Baneblade.kit"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/Baneblade.kit"),"3d6fe409c0c193d9b26a4750d4df9f5e664148562420f5654023c2afe597404c"),
        "KillBursta.kit"=>District.Checked(Princeps.Ground.SunreachPlugin.Asset("Kit/KillBursta.kit"),"ad5a944385d0f71602c777cda73d05c61d370c68400b0760cb4b64d787b3f5ce"),
        _=>throw new InvalidDataException("No transport entry "+name)
    };
}
