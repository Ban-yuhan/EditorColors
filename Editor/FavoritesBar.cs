using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace EditorColors
{
    /// <summary>
    /// ⑩ 즐겨찾기 바. Project 창 맨 아래(경로 표시줄 바로 위)에 즐겨찾기 폴더 버튼을 붙인다 (개인 설정).
    /// Project 창은 IMGUI라 영역을 밀어낼 수 없어 rootVisualElement 위에 겹쳐 그린다 → 보통 비어 있는 목록 맨 아래에 겹친다.
    /// </summary>
    [InitializeOnLoad]
    static class FavoritesBar
    {
        const string BarName = "editorcolors-favorites";
        static readonly Type BrowserType = typeof(Editor).Assembly.GetType("UnityEditor.ProjectBrowser");
        static readonly FieldInfo BottomBarRect = BrowserType?.GetField("m_BottomBarRect", BindingFlags.Instance | BindingFlags.NonPublic);
        static double nextScan;

        static FavoritesBar()
        {
            EditorApplication.update += Scan;
            PersonalPrefs.FavoritesChanged += RebuildAll;
            Features.Changed += RebuildAll;
        }

        /// <summary>새로 연 Project 창에도 붙도록 0.5초마다 확인</summary>
        static void Scan()
        {
            if (EditorApplication.timeSinceStartup < nextScan || BrowserType == null) return;
            nextScan = EditorApplication.timeSinceStartup + 0.5;
            foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(BrowserType))
                if (w.rootVisualElement.Q(BarName) == null) Build(w);
        }

        static void RebuildAll()
        {
            if (BrowserType == null) return;
            foreach (EditorWindow w in Resources.FindObjectsOfTypeAll(BrowserType)) Build(w);
        }

        static void Build(EditorWindow w)
        {
            w.rootVisualElement.Q(BarName)?.RemoveFromHierarchy();
            var favs = PersonalPrefs.Favorites;
            var bar = new Toolbar { name = BarName };
            // 비어 있어도 붙여 둔다 (Scan이 매번 다시 만들지 않게). 끄거나 없으면 숨김
            bar.style.display = Features.On(Feature.Favorites) && favs.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            bar.style.position = Position.Absolute;
            bar.style.left = 0;
            bar.style.right = 0;
            bar.style.bottom = 0;
            bar.style.height = 21;
            bar.style.overflow = Overflow.Hidden;
            bar.schedule.Execute(() => FollowPathBar(w, bar)).Every(100); // 경로 표시줄은 선택에 따라 생기고 사라진다

            foreach (var guid in favs)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) continue;
                var b = new ToolbarButton(() => Go(w, path)) { text = "★ " + Path.GetFileName(path), tooltip = path + "\n우클릭: 즐겨찾기 해제" };
                b.style.flexShrink = 0; // 글자를 줄이지 않고 통째로 숨긴다 (FitButtons)
                b.RegisterCallback<ContextClickEvent>(_ => PersonalPrefs.SetFavorite(guid, false));
                bar.Add(b);
            }

            // 다 안 들어가면 오른쪽 끝에 ⋯ : 누르면 전체 즐겨찾기 목록
            var more = new ToolbarButton { text = "⋯", tooltip = "전체 즐겨찾기" };
            more.clicked += () => FavoritesPopup.Show(w, more.worldBound);
            more.style.position = Position.Absolute;
            more.style.right = 0;
            more.style.top = 0; // absolute라 줄 높이로 안 늘어난다: 위아래를 붙여 다른 버튼과 같은 높이로
            more.style.bottom = 0;
            more.style.width = MoreWidth;
            more.visible = false;
            bar.Add(more);

            bar.RegisterCallback<GeometryChangedEvent>(_ => FitButtons(bar, more));
            w.rootVisualElement.Add(bar);
        }

        const float MoreWidth = 24;

        /// <summary>창 너비에 맞춰 들어가는 버튼만 보이게. visible은 레이아웃을 안 바꿔서 버튼 위치·너비는 그대로 잴 수 있다.</summary>
        static void FitButtons(VisualElement bar, VisualElement more)
        {
            float width = bar.layout.width;
            var last = bar.childCount > 1 ? bar[bar.childCount - 2] : null;
            bool overflow = last != null && last.layout.xMax > width;
            float limit = overflow ? width - MoreWidth : width;
            for (int i = 0; i < bar.childCount - 1; i++) bar[i].visible = bar[i].layout.xMax <= limit;
            more.visible = overflow;
        }


        /// <summary>경로 표시줄(m_BottomBarRect)이 있으면 그 바로 위, 그 줄과 같은 칸 너비로. 없으면 창 맨 아래.</summary>
        static void FollowPathBar(EditorWindow w, VisualElement bar)
        {
            if (BottomBarRect?.GetValue(w) is not Rect r || r.height <= 0)
            {
                bar.style.left = 0;
                bar.style.bottom = 0;
                return;
            }
            bar.style.left = r.x;
            bar.style.bottom = w.rootVisualElement.layout.height - r.y;
        }

        /// <summary>두 칸 보기: 그 폴더 내용 열기. 한 칸 보기: 폴더 선택 · 펼친 트리에서 보여 주기.</summary>
        internal static void Go(EditorWindow browser, string path)
        {
            var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (obj == null) return;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            bool twoColumn = BrowserType.GetField("m_ViewMode", flags)?.GetValue(browser)?.ToString() == "TwoColumns";
            var show = BrowserType.GetMethod("ShowFolderContents", flags);
            if (twoColumn && show != null) show.Invoke(browser, new object[] { obj.GetEntityId(), true });
            else
            {
                Selection.activeObject = obj;
                EditorGUIUtility.PingObject(obj);
            }
            browser.Focus();
        }

        [MenuItem("Assets/Editor Colors/즐겨찾기 추가 · 해제", false, 2001)]
        static void ToggleFavorite()
        {
            var g = Selection.assetGUIDs[0];
            PersonalPrefs.SetFavorite(g, !PersonalPrefs.IsFavorite(g));
        }

        [MenuItem("Assets/Editor Colors/즐겨찾기 추가 · 해제", true)]
        static bool CanToggleFavorite() => Features.On(Feature.Favorites) && Selection.assetGUIDs.Length == 1 && AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(Selection.assetGUIDs[0]));
    }
}
