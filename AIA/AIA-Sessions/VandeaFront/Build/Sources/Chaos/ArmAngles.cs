// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// From arm_arcs.py. Parent axes use p and model axes use m. Angles in degrees.
namespace Demeisen.Chaos;
internal static partial class ArmBank {
    const string BlueHash="34c4663a0dca6fcac0357f41a90516a7a7bf2155fe9010fb7c298c43e3a65f2c";
    static readonly Arc[][] Blue=new Arc[][]{
        new Arc[]{ // idle
            new(19,"px",-1.35f,new Key[]{new(26,0f),new(38,37f),new(46,37f),new(64,30f),new(71,23f),new(76,8f),new(78,8f),new(86,0f)}),
            new(19,"px",-0.7f,new Key[]{new(91,0f),new(97,6f),new(100,6f),new(106,0f)}),
            new(23,"pz",-0.65f,new Key[]{new(95,0f),new(101,31f),new(104,31f),new(110,0f)}),
            new(33,"my",1f,new Key[]{new(88,0f),new(98,12f),new(105,14f),new(106,14f),new(112,10.5f),new(115,10.5f),new(125,0f)}),
            new(33,"my",-1.2f,new Key[]{new(150,0f),new(156,6f),new(161,6f),new(167,0f)}),
            new(36,"py",1f,new Key[]{new(94,0f),new(100,11f),new(104,11f),new(110,0f)}),
            new(36,"my",0f,new Key[]{new(104,0f),new(112,-45f),new(118,-45f),new(126,0f)}),
            new(36,"py",-0.8f,new Key[]{new(149,0f),new(156,27f),new(164,27f),new(171,0f)}),
            new(36,"py",-0.4f,new Key[]{new(175,0f),new(184,44f),new(193,44f),new(202,0f)}),
            new(19,"twist",0f,new Key[]{new(166,0f),new(172,-18f),new(182,-18f),new(185,0f)}),
            new(23,"twist",0f,new Key[]{new(66,0f),new(72,30f),new(74,42f),new(75,42f),new(78,27f),new(84,0f)}),
            new(23,"px",-0.95f,new Key[]{new(84,0f),new(89,-12f),new(96,-12f),new(98,-17f),new(100,-17f),new(106,0f)}),
        },
        new Arc[]{ // move
        },
        new Arc[]{ // range
            new(33,"mx",0f,new Key[]{new(8,0f),new(15,6f),new(20,6f),new(27,0f)}),
            new(34,"mz",1.5f,new Key[]{new(8,0f),new(15,-20f),new(20,-20f),new(27,0f)}),
            new(33,"pz",1f,new Key[]{new(53,0f),new(60,-17f),new(65,-17f),new(72,0f)}),
            new(36,"my",1f,new Key[]{new(68,0f),new(74,-6f),new(78,-6f),new(84,0f)}),
            new(23,"mz",0f,new Key[]{new(48,0f),new(53,8f),new(59,8f),new(64,0f)}),
            new(33,"my",0f,new Key[]{new(0,0f),new(3,8f),new(6,8f),new(11,0f)}),
        },
        new Arc[]{ // melee
            new(19,"my",2f,new Key[]{new(17,0f),new(22,-5f),new(23,-5f),new(28,0f)}),
            new(23,"px",0f,new Key[]{new(21,0f),new(27,-7f),new(34,-7f),new(40,0f)}),
            new(33,"my",-1.15f,new Key[]{new(16,0f),new(22,32f),new(27,32f),new(33,0f)}),
            new(36,"py",0f,new Key[]{new(17,0f),new(23,22f),new(28,22f),new(34,0f)}),
            new(36,"my",-1.2f,new Key[]{new(41,0f),new(48,-14f),new(57,-14f),new(60,0f)}),
            new(19,"pz",-0.95f,new Key[]{new(17,0f),new(22,27f),new(28,27f),new(33,0f)}),
            new(19,"mx",-0.95f,new Key[]{new(26,0f),new(31,-25f),new(45,-25f),new(50,0f)}),
        },
    };
    static readonly Borrow[][] BlueSources=new Borrow[][]{
        new Borrow[]{ // idle
            new(23,0,112,new Key[]{new(176,0f),new(183,0.78f),new(187,0.82f),new(194,0f)}),
        },
        new Borrow[]{ // move
        },
        new Borrow[]{ // range
        },
        new Borrow[]{ // melee
        },
    };
    const string ShadowHash="c15d36d8a2cb9647c040dd15656fce19f61a6a271ddb309e3eb806123db43c2f";
    static readonly Arc[][] Shadow=new Arc[][]{
        new Arc[]{ // idle
            new(19,"mx",-1.2f,new Key[]{new(24,0f),new(37,46f),new(45,46f),new(62,42f),new(70,37f),new(78,0f)}),
            new(19,"twist",0f,new Key[]{new(22,0f),new(29,-10f),new(35,-10f),new(42,0f)}),
            new(19,"px",-0.8f,new Key[]{new(68,0f),new(74,10f),new(78,10f),new(84,0f)}),
            new(23,"px",-1.35f,new Key[]{new(95,0f),new(101,-32f),new(104,-32f),new(110,0f)}),
            new(23,"twist",0f,new Key[]{new(71,0f),new(76,24f),new(79,24f),new(84,0f)}),
            new(23,"mx",-1.3f,new Key[]{new(108,0f),new(119,-34f),new(128,-30f),new(145,-26f),new(160,-34f),new(176,-34f),new(183,0f)}),
            new(33,"my",1f,new Key[]{new(89,0f),new(96,19f),new(101,19f),new(108,0f)}),
            new(33,"py",0f,new Key[]{new(147,0f),new(154,-15f),new(164,-15f),new(171,0f)}),
            new(36,"mx",-1.2f,new Key[]{new(104,0f),new(112,46f),new(118,46f),new(126,0f)}),
            new(36,"py",-0.8f,new Key[]{new(149,0f),new(156,27f),new(164,27f),new(171,0f)}),
            new(36,"py",-0.8f,new Key[]{new(175,0f),new(184,44f),new(193,44f),new(202,0f)}),
            new(19,"twist",0f,new Key[]{new(166,0f),new(172,-18f),new(182,-18f),new(188,0f)}),
            new(23,"twist",0f,new Key[]{new(67,0f),new(72,27f),new(77,27f),new(82,0f)}),
            new(23,"twist",0f,new Key[]{new(84,0f),new(89,18f),new(98,18f),new(103,0f)}),
        },
        new Arc[]{ // move
        },
        new Arc[]{ // range
            new(23,"px",-0.95f,new Key[]{new(0,0f),new(3,-23f),new(5,-23f),new(11,0f)}),
            new(33,"pz",0f,new Key[]{new(55,0f),new(61,-10f),new(65,-10f),new(71,0f)}),
            new(19,"px",-1f,new Key[]{new(65,0f),new(71,7f),new(79,7f),new(85,0f)}),
        },
        new Arc[]{ // melee
            new(19,"px",-0.8f,new Key[]{new(12,0f),new(18,24f),new(21,24f),new(27,0f)}),
            new(19,"px",-0.65f,new Key[]{new(22,0f),new(28,13f),new(33,13f),new(39,0f)}),
            new(23,"mz",-0.7f,new Key[]{new(14,0f),new(20,23f),new(23,23f),new(29,0f)}),
            new(33,"my",-1.15f,new Key[]{new(16,0f),new(22,48f),new(27,48f),new(33,0f)}),
            new(36,"my",-1.15f,new Key[]{new(17,0f),new(23,-39f),new(28,-39f),new(34,0f)}),
            new(36,"mz",0f,new Key[]{new(20,0f),new(25,-12f),new(28,-12f),new(33,0f)}),
            new(36,"my",-1.2f,new Key[]{new(41,0f),new(48,-14f),new(57,-14f),new(60,0f)}),
            new(19,"twist",0f,new Key[]{new(31,0f),new(36,-8f),new(41,-8f),new(46,0f)}),
        },
    };
    static readonly Borrow[][] ShadowSources=new Borrow[][]{
        new Borrow[]{ // idle
            new(23,0,115,new Key[]{new(176,0f),new(182,0.9f),new(187,0.9f),new(193,0f)}),
            new(19,2,82,new Key[]{new(85,0f),new(92,0.4f),new(101,0.4f),new(108,0f)}),
        },
        new Borrow[]{ // move
        },
        new Borrow[]{ // range
        },
        new Borrow[]{ // melee
        },
    };
}
