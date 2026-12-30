// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
using System;
using System.Collections.Generic;
namespace Demeisen.Chaos.Sound;
internal static partial class LegionCalls {
    internal const string Receipt="8F2048263AD46FAF88BCA6707724036B855385F4E5778F11BE443B4C2768DC3D";
    internal const int Size=118315546, Count=1004, Events=1544;
    internal static readonly Dictionary<string,string> Speakers=new(StringComparer.Ordinal) {
        ["unit_cha_khorne_berserker"]="berzerker",
        ["unit_cha_lord_khorne"]="lord",
        ["unit_cha_lord_nurgle"]="lord",
        ["unit_cha_lord_slaanesh"]="lord",
        ["unit_cha_lord_terminator"]="lord",
        ["unit_cha_marine"]="csm",
        ["unit_cha_rise_blightguard"]="plague",
        ["unit_cha_rise_butcher"]="walker",
        ["unit_cha_rise_coven_guard"]="warped",
        ["unit_cha_rise_dreadnought"]="walker",
        ["unit_cha_rise_ecstatic_guard"]="csm",
        ["unit_cha_rise_leviathan"]="walker",
        ["unit_cha_rise_red_leviathan"]="walker",
        ["unit_cha_rise_rifles"]="cultist",
        ["unit_cha_rise_tzeentch"]="lord",
        ["unit_cha_sorcerer"]="sorcerer",
        ["unit_cha_terminator"]="csm",
        ["unit_cha_terminator_khorne"]="butcher",
    };
}
