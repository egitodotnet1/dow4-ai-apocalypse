// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Only immutable receipts cross between the simulation and the local UI.
namespace NorthVandea;
internal enum LatchChoice { None,Open,Close,Override,Bombard,Cease }
internal readonly record struct Hand(OperatorKey Operator,LatchChoice Choice) {
    internal bool Valid=>Operator.Good&&!Operator.Computer&&Choice!=LatchChoice.None;
    internal bool Battery=>Choice is LatchChoice.Bombard or LatchChoice.Cease;
}
internal readonly record struct SignalBox(Hand Crew,Hand Weapon,HealthBar Skin,int Progress,int Own,
                                         bool Busy,bool Contact,int Capacity,bool Resetting=false){
    internal Hand Offer=>Crew.Valid?Crew:Weapon;
}
internal readonly record struct Switches(SignalBox West,SignalBox South){
    internal SignalBox At(GateId id)=>id==GateId.West?West:South;
}
internal sealed record LocalOrder(long Generation,int Issued,int Slot,GateId Gate,Hand Contact){
    internal bool Recent(long expected,int time,int hz,int local)=>
        Generation==expected&&Slot==local&&Issued>=0&&time>=Issued&&time-Issued<=System.Math.Max(1,hz/3)&&
        local is >=1 and <=4&&Contact.Operator.Slot==local&&Contact.Valid&&Gate is GateId.West or GateId.South;
}
