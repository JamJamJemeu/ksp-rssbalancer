using UnityEngine;

namespace RSSBalancer
{
    /// <summary>Wspólne proste rysowanie w IMGUI (linie, prostokąty, okręgi) – jedna biała tekstura 1×1 dla wszystkich okien.</summary>
    public static class Draw
    {
        private static Texture2D px;

        public static Texture2D Pixel
        {
            get
            {
                if (px == null)
                {
                    px = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                    px.SetPixel(0, 0, Color.white); px.Apply();
                }
                return px;
            }
        }

        private static System.Reflection.MethodInfo unclip;
        private static bool unclipTried;

        /// <summary>
        /// Obrót rysowania wokół punktu, poprawny także w oknie skalowanym przez GUI.matrix. GUIUtility.RotateAroundPivot
        /// mnoży obrót PRZED macierzą okna, więc przy skali ≠ 1 obraca wokół złego punktu (АП-105 po zeskalowaniu:
        /// wskazówki i róża ПНП „rozjechane”). Tu obrót jest w układzie okna: M · T(p) · R · T(−p).
        /// </summary>
        public static void RotateAround(float angle, Vector2 pivot)
        {
            Matrix4x4 m = GUI.matrix;
            if (m == Matrix4x4.identity) { GUIUtility.RotateAroundPivot(angle, pivot); return; }
            if (!unclipTried)
            {
                unclipTried = true;
                System.Type t = typeof(GUI).Assembly.GetType("UnityEngine.GUIClip");
                if (t != null) unclip = t.GetMethod("Unclip", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(Vector2) }, null);
            }
            if (unclip == null) { GUIUtility.RotateAroundPivot(angle, pivot); return; }
            GUI.matrix = Matrix4x4.identity;
            Vector2 v = (Vector2)unclip.Invoke(null, new object[] { pivot });
            Vector3 v3 = new Vector3(v.x, v.y, 0f);
            GUI.matrix = m * Matrix4x4.TRS(v3, Quaternion.Euler(0f, 0f, angle), Vector3.one) * Matrix4x4.TRS(-v3, Quaternion.identity, Vector3.one);
        }

        public static void Fill(Rect r, Color c) { Color oc = GUI.color; GUI.color = c; GUI.DrawTexture(r, Pixel); GUI.color = oc; }

        public static void Line(Vector2 a, Vector2 b, Color c, float w = 1.5f)
        {
            Vector2 d = b - a; float len = d.magnitude; if (len < 0.1f) return;
            float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Matrix4x4 m = GUI.matrix; Color oc = GUI.color;
            GUI.color = c;
            RotateAround(ang, a);
            GUI.DrawTexture(new Rect(a.x, a.y - w / 2, len, w), Pixel);
            GUI.matrix = m; GUI.color = oc;
        }

        public static void Box(Rect r, Color c, float w = 1.2f)
        {
            Line(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), c, w); Line(new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), c, w);
            Line(new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), c, w); Line(new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMin), c, w);
        }

        public static void Dashed(Vector2 a, Vector2 b, Color c, float w = 1.3f, float dash = 7, float gap = 5)
        {
            Vector2 d = b - a; float len = d.magnitude; if (len < 0.1f) return;
            Vector2 u = d / len;
            for (float t = 0; t < len; t += dash + gap) Line(a + u * t, a + u * Mathf.Min(len, t + dash), c, w);
        }

        /// <summary>Okrąg z n odcinków.</summary>
        public static void Circle(Vector2 c, float r, Color col, float w = 1.2f, int n = 36)
        {
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2 / n, a1 = (i + 1) * Mathf.PI * 2 / n;
                Line(c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, col, w);
            }
        }

        /// <summary>Trójkąt-wskaźnik z wierzchołkiem w tip; dir 0 = w prawo, 180 = w lewo.</summary>
        public static void Tri(Vector2 tip, float dir, Color c, float s = 7)
        {
            float a = dir * Mathf.Deg2Rad;
            Vector2 f = new Vector2(Mathf.Cos(a), Mathf.Sin(a)), n = new Vector2(-f.y, f.x);
            Vector2 b1 = tip - f * s + n * s * 0.6f, b2 = tip - f * s - n * s * 0.6f;
            Line(tip, b1, c); Line(b1, b2, c); Line(b2, tip, c);
        }

        /// <summary>Mosiężny wkręt ze SovietSkin (12×12).</summary>
        public static void Screw(float x, float y) { GUI.DrawTexture(new Rect(x, y, 12, 12), SovietSkin.Screw); }
    }
}
