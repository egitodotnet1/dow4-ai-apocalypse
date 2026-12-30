// (c) 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
// Exact pinned policy, including the link to the unchanged roster file.
namespace Demeisen.Chaos;
internal static class WinPlan {
    internal static WinTrack Read(RankBook book)=>new WinTrack(book,System.Convert.FromBase64String(
        "ewogICJzY2hlbWEiOiAxLAogICJmYWN0aW9uIjogNiwKICAieHBLZXkiOiAiZmFjdGlvbl82IiwKICAid2luIjogMywKICAi"+
        "bG9zcyI6IDEsCiAgImNhcCI6IDEyNiwKICAicm9zdGVyU2hhMjU2IjogIjJiNGRjZDdlMWNkNTk1ZmI1NzI1MTFmZDFkYmYz"+
        "MmNhMmFlN2U1Zjg0OGE5ZGVhYTYzMTVhZTgzZTIzYmI0NWIiLAogICJyb3dzIjogWwogICAgewogICAgICAicmFuayI6IDEs"+
        "CiAgICAgICJwb2ludHMiOiAwCiAgICB9LAogICAgewogICAgICAicmFuayI6IDIsCiAgICAgICJwb2ludHMiOiAzCiAgICB9"+
        "LAogICAgewogICAgICAicmFuayI6IDMsCiAgICAgICJwb2ludHMiOiA2CiAgICB9LAogICAgewogICAgICAicmFuayI6IDQs"+
        "CiAgICAgICJwb2ludHMiOiA5CiAgICB9LAogICAgewogICAgICAicmFuayI6IDUsCiAgICAgICJwb2ludHMiOiAxMgogICAg"+
        "fSwKICAgIHsKICAgICAgInJhbmsiOiA2LAogICAgICAicG9pbnRzIjogMTUKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjog"+
        "NywKICAgICAgInBvaW50cyI6IDE4CiAgICB9LAogICAgewogICAgICAicmFuayI6IDgsCiAgICAgICJwb2ludHMiOiAyMQog"+
        "ICAgfSwKICAgIHsKICAgICAgInJhbmsiOiA5LAogICAgICAicG9pbnRzIjogMjQKICAgIH0sCiAgICB7CiAgICAgICJyYW5r"+
        "IjogMTAsCiAgICAgICJwb2ludHMiOiAyNwogICAgfSwKICAgIHsKICAgICAgInJhbmsiOiAxMSwKICAgICAgInBvaW50cyI6"+
        "IDMwCiAgICB9LAogICAgewogICAgICAicmFuayI6IDEyLAogICAgICAicG9pbnRzIjogMzMKICAgIH0sCiAgICB7CiAgICAg"+
        "ICJyYW5rIjogMTMsCiAgICAgICJwb2ludHMiOiAzNgogICAgfSwKICAgIHsKICAgICAgInJhbmsiOiAxNCwKICAgICAgInBv"+
        "aW50cyI6IDM5CiAgICB9LAogICAgewogICAgICAicmFuayI6IDE1LAogICAgICAicG9pbnRzIjogNDIKICAgIH0sCiAgICB7"+
        "CiAgICAgICJyYW5rIjogMTYsCiAgICAgICJwb2ludHMiOiA0NQogICAgfSwKICAgIHsKICAgICAgInJhbmsiOiAxNywKICAg"+
        "ICAgInBvaW50cyI6IDQ4CiAgICB9LAogICAgewogICAgICAicmFuayI6IDE4LAogICAgICAicG9pbnRzIjogNTEKICAgIH0s"+
        "CiAgICB7CiAgICAgICJyYW5rIjogMTksCiAgICAgICJwb2ludHMiOiA1NAogICAgfSwKICAgIHsKICAgICAgInJhbmsiOiAy"+
        "MCwKICAgICAgInBvaW50cyI6IDU3CiAgICB9LAogICAgewogICAgICAicmFuayI6IDIxLAogICAgICAicG9pbnRzIjogNjAK"+
        "ICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMjIsCiAgICAgICJwb2ludHMiOiA2NgogICAgfSwKICAgIHsKICAgICAgInJh"+
        "bmsiOiAyMywKICAgICAgInBvaW50cyI6IDY5CiAgICB9LAogICAgewogICAgICAicmFuayI6IDI0LAogICAgICAicG9pbnRz"+
        "IjogNzIKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMjUsCiAgICAgICJwb2ludHMiOiA3NQogICAgfSwKICAgIHsKICAg"+
        "ICAgInJhbmsiOiAyNiwKICAgICAgInBvaW50cyI6IDc4CiAgICB9LAogICAgewogICAgICAicmFuayI6IDI3LAogICAgICAi"+
        "cG9pbnRzIjogODEKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMjgsCiAgICAgICJwb2ludHMiOiA4NAogICAgfSwKICAg"+
        "IHsKICAgICAgInJhbmsiOiAyOSwKICAgICAgInBvaW50cyI6IDg3CiAgICB9LAogICAgewogICAgICAicmFuayI6IDMwLAog"+
        "ICAgICAicG9pbnRzIjogOTAKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMzEsCiAgICAgICJwb2ludHMiOiA5MwogICAg"+
        "fSwKICAgIHsKICAgICAgInJhbmsiOiAzMiwKICAgICAgInBvaW50cyI6IDk2CiAgICB9LAogICAgewogICAgICAicmFuayI6"+
        "IDMzLAogICAgICAicG9pbnRzIjogOTkKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMzQsCiAgICAgICJwb2ludHMiOiAx"+
        "MDIKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMzUsCiAgICAgICJwb2ludHMiOiAxMDUKICAgIH0sCiAgICB7CiAgICAg"+
        "ICJyYW5rIjogMzYsCiAgICAgICJwb2ludHMiOiAxMDgKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMzcsCiAgICAgICJw"+
        "b2ludHMiOiAxMTEKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogMzgsCiAgICAgICJwb2ludHMiOiAxMTQKICAgIH0sCiAg"+
        "ICB7CiAgICAgICJyYW5rIjogMzksCiAgICAgICJwb2ludHMiOiAxMTcKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogNDAs"+
        "CiAgICAgICJwb2ludHMiOiAxMjAKICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogNDEsCiAgICAgICJwb2ludHMiOiAxMjMK"+
        "ICAgIH0sCiAgICB7CiAgICAgICJyYW5rIjogNDIsCiAgICAgICJwb2ludHMiOiAxMjYKICAgIH0KICBdLAogICJtaWdyYXRp"+
        "b24iOiB7CiAgICAibW9kZSI6ICJvbmNlX2JlZm9yZV9maXJzdF9lbGlnaWJsZV9yZXN1bHQiLAogICAgInNvdXJjZSI6ICJ2"+
        "ZXJpZmllZF9sb2NhbF9wcmVfYXdhcmRfZmFjdGlvbl82IiwKICAgICJpbnRlcnZhbCI6ICJuYXRpdmVfb3JkaW5hbCIsCiAg"+
        "ICAic2VlZCI6ICJsb3dQb2ludHMgKyAoeHAgLSBsb3dYUCkgKiAoaGlnaFBvaW50cyAtIGxvd1BvaW50cykgLyAoaGlnaFhQ"+
        "IC0gbG93WFApIiwKICAgICJwcmVjaXNpb24iOiAiZXhhY3RfcmF0aW9uYWwiLAogICAgImF0Q2FwIjogMTI2LAogICAgInZl"+
        "cmlmaWVkRmlyc3RVc2UiOiAwLAogICAgInVudmVyaWZpZWQiOiAiZGVmZXIiLAogICAgInN1YnNlcXVlbnROYXRpdmVYUCI6"+
        "ICJkaXNwbGF5X29ubHkiCiAgfQp9Cg=="));
}
