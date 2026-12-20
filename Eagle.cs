using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Hræsvelgr, the eagle at the top of the world tree whose wings make the wind: a boss built from a scaled-up,
    /// recoloured Volture, with its nest high on the tree. Offer three Volture eggs at the nest's egg to call it;
    /// once it is beaten, the egg grants its power (Updraft: slow falling, no fall damage).
    /// </summary>
    internal static class Eagle
    {
        internal const string BossName = "Hraesvelgr", TrophyName = "TrophyHraesvelgr", FeatherName = "HraesvelgrFeather",
            PowerName = "GP_Hraesvelgr", DefeatedKey = "defeated_hraesvelgr";
        private const float Scale = 7f;
        internal const float TowerFree = 230f;   // no Dvergr tower within 200 m of the nest (plus a tower's own size)
        internal const float PlantFree = 60f;
        private const int EggsNeeded = 3;
        // The nest's spot on the tree, in vanilla coordinates (chosen in game), so it moves with the tree.
        private static readonly Vector3 NestVanilla = new Vector3(-8624f + 5940f, 3001f, -1207f);

        internal static bool HasNest;
        internal static Vector3 Nest;
        private static GameObject _nestRoot;

        // ---------------------------------------------------------------- prefabs

        internal static void Register()
        {
            PrefabManager.OnVanillaPrefabsAvailable += CreatePrefabs;
            ItemManager.OnItemsRegistered += BorrowPowerSounds;
        }

        /// <summary>Using the power: the same sound and effect as Moder's power.</summary>
        private static void BorrowPowerSounds()
        {
            var db = ObjectDB.instance;
            if (db == null) return;
            var ours = db.GetStatusEffect(PowerName.GetStableHashCode());
            var moder = db.GetStatusEffect("GP_Moder".GetStableHashCode());
            if (ours != null && moder != null) ours.m_startEffects = moder.m_startEffects;
            else YggdrasilPlugin.Log.LogWarning($"Power sounds: ours {ours != null}, Moder's {moder != null}");
        }

        /// <summary>Taking the power: the effect and sound a boss stone makes.</summary>
        private static void TakePowerEffects(Vector3 at, Player p)
        {
            var stone = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab("BossStone_DragonQueen") : null;
            var stand = stone != null ? stone.GetComponentInChildren<ItemStand>(true) : null;
            if (stand == null) { YggdrasilPlugin.Log.LogWarning("No boss stone effects to borrow"); return; }
            stand.m_activatePowerEffects.Create(at, Quaternion.identity);
            stand.m_activatePowerEffectsPlayer.Create(p.transform.position, Quaternion.identity, p.transform);
        }

        private static void CreatePrefabs()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= CreatePrefabs;
            try
            {
                var trophy = CloneItem(TrophyName, "TrophyVolture", "Hræsvelgr trophy", "The head of the wind-eagle from the top of the world tree.");
                var feather = CloneItem(FeatherName, "Feathers", "Hræsvelgr feather", "A feather from the wind-eagle. Light as air; it wants to go up.");
                if (feather != null)
                {
                    var sh = feather.GetComponent<ItemDrop>().m_itemData.m_shared;
                    sh.m_maxStackSize = 50;
                    sh.m_icons = sh.m_icons.Select(BrownSprite).ToArray();   // brown, like the eagle
                    Recolour(feather);                                         // and the dropped feather itself
                }
                CreatePower(trophy);
                CreateCape(feather);
                CreateBoss(trophy, feather);
            }
            catch (System.Exception e) { YggdrasilPlugin.Log.LogError("Eagle prefabs failed: " + e); }
        }

        private static GameObject CloneItem(string name, string from, string display, string description)
        {
            var go = PrefabManager.Instance.CreateClonedPrefab(name, from);
            if (go == null) { YggdrasilPlugin.Log.LogWarning($"No {from} to clone"); return null; }
            var shared = go.GetComponent<ItemDrop>().m_itemData.m_shared;
            shared.m_name = display;
            shared.m_description = description;
            ItemManager.Instance.AddItem(new CustomItem(go, false));
            return go;
        }

        /// <summary>The Hræsvelgr cape: a brown feather cape that lets you hover and climb (see Glide).</summary>
        private static void CreateCape(GameObject feather)
        {
            var cape = PrefabManager.Instance.CreateClonedPrefab(Glide.CapeName, "CapeFeather");
            if (cape == null) { YggdrasilPlugin.Log.LogWarning("No CapeFeather to clone"); return; }
            var sh = cape.GetComponent<ItemDrop>().m_itemData.m_shared;
            sh.m_name = "Hræsvelgr cape";
            sh.m_description = "Wings of the wind-eagle. Hover in the air; hold crouch to sink, hold jump to climb.";
            sh.m_icons = sh.m_icons.Select(BrownSprite).ToArray();
            Recolour(cape, 0.6f);

            var se = ScriptableObject.CreateInstance<SE_Stats>();
            se.name = Glide.CapeEffect;
            se.m_name = "Hræsvelgr's wings";
            se.m_tooltip = "Hover in the air. Crouch: sink. Jump: climb (uses stamina). No fall damage.";
            se.m_fallDamageModifier = -1f;
            if (sh.m_icons.Length > 0) se.m_icon = sh.m_icons[0];
            ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(se, false));
            sh.m_equipStatusEffect = se;

            ItemManager.Instance.AddItem(new CustomItem(cape, false, new ItemConfig
            {
                CraftingStation = CraftingStations.GaldrTable,
                Requirements = new[] { new RequirementConfig("CapeFeather", 1), new RequirementConfig(FeatherName, 3) },
            }));
        }

        private static void DumpMaterials(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    var parts = new List<string>();
                    var sh = m.shader;
                    for (int i = 0; i < sh.GetPropertyCount(); i++)
                    {
                        var n = sh.GetPropertyName(i);
                        var t = sh.GetPropertyType(i);
                        if (t == UnityEngine.Rendering.ShaderPropertyType.Texture) parts.Add(n + "=" + (m.GetTexture(n) != null ? m.GetTexture(n).name : "-"));
                        else if (t == UnityEngine.Rendering.ShaderPropertyType.Color) parts.Add(n + "=" + m.GetColor(n));
                    }
                    YggdrasilPlugin.Log.LogInfo($"[mat] {go.name}/{r.name} ({r.GetType().Name}) {m.name} shader {sh.name}: " + string.Join(", ", parts));
                }
        }

        private static void CreatePower(GameObject trophy)
        {
            var se = ScriptableObject.CreateInstance<SE_Stats>();
            se.name = PowerName;
            se.m_name = "Hræsvelgr";
            se.m_tooltip = "Wind beneath you: hover in the air; jump for a gust upwards and hold jump to climb, at no stamina cost; crouch to sink. Stronger with Hræsvelgr's cape. No fall damage.";
            se.m_startMessage = "The wind holds you up";
            se.m_startMessageType = MessageHud.MessageType.Center;
            se.m_ttl = 300f;
            se.m_cooldown = 1200f;
            se.m_fallDamageModifier = -1f;
            var icons = trophy != null ? trophy.GetComponent<ItemDrop>().m_itemData.m_shared.m_icons : null;
            if (icons != null && icons.Length > 0) se.m_icon = icons[0];
            ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(se, false));
        }

        private static void CreateBoss(GameObject trophy, GameObject feather)
        {
            var boss = PrefabManager.Instance.CreateClonedPrefab(BossName, "Volture");
            if (boss == null) { YggdrasilPlugin.Log.LogWarning("No Volture to clone"); return; }
            boss.transform.localScale = Vector3.one * Scale;

            var c = boss.GetComponent<Character>();
            c.m_name = "Hræsvelgr";
            c.m_boss = true;
            c.m_health = 12000f;
            c.m_defeatSetGlobalKey = DefeatedKey;
            c.m_faction = Character.Faction.Boss;

            var ai = boss.GetComponent<BaseAI>();
            if (ai != null)
            {
                ai.m_viewRange = 250f;          // sees you from far off, all around
                ai.m_viewAngle = 300f;
                ai.m_hearRange = 250f;
                if (ai is MonsterAI m) { m.m_alertRange = 250f; m.m_maxChaseDistance = 0f; m.m_enableHuntPlayer = true; }
                ai.m_flyAltitudeMax *= 2f;      // keep its low pass low, so it comes down to you
                ai.m_flyAbsMinAltitude = 0f;
            }

            // Its attacks, scaled to its size (cloned so the ordinary Volture is unchanged).
            var h = boss.GetComponent<Humanoid>();
            if (h != null && h.m_defaultItems != null)
                h.m_defaultItems = h.m_defaultItems.Where(x => x != null).Select(x =>
                {
                    var w = PrefabManager.Instance.CreateClonedPrefab(x.name + "_" + BossName, x);
                    var sh = w.GetComponent<ItemDrop>().m_itemData.m_shared;
                    sh.m_aiAttackRange *= Scale;
                    sh.m_aiAttackRangeMin *= Scale;
                    var at = sh.m_attack;
                    if (at != null)
                    {
                        YggdrasilPlugin.Log.LogInfo($"Hræsvelgr attack {x.name}: type {at.m_attackType}, joint '{at.m_attackOriginJoint}', range {at.m_attackRange}, height {at.m_attackHeight}, " +
                                                    $"width {at.m_attackRayWidth}+{at.m_attackRayWidthCharExtra}, charH {at.m_attackHeightChar1}/{at.m_attackHeightChar2}, maxY {at.m_maxYAngle}, angle {at.m_attackAngle}, " +
                                                    $"ai range {sh.m_aiAttackRange} min {sh.m_aiAttackRangeMin} maxAngle {sh.m_aiAttackMaxAngle}");
                        at.m_attackRange *= Scale; at.m_attackHeight *= Scale; at.m_attackOffset *= Scale;
                        at.m_attackRayWidth *= Scale; at.m_attackRayWidthCharExtra *= Scale;
                        at.m_attackHeightChar1 *= Scale; at.m_attackHeightChar2 *= Scale;
                        at.m_maxYAngle = Mathf.Max(at.m_maxYAngle, 70f);          // it is far above you: let it strike down
                        at.m_attackAngle = Mathf.Max(at.m_attackAngle, 120f);
                    }
                    sh.m_aiAttackMaxAngle = Mathf.Max(sh.m_aiAttackMaxAngle, 30f);
                    sh.m_damages.Modify(4f);
                    ItemManager.Instance.AddItem(new CustomItem(w, false));
                    return w;
                }).ToArray();

            var drop = boss.GetComponent<CharacterDrop>() ?? boss.AddComponent<CharacterDrop>();
            drop.m_drops = new List<CharacterDrop.Drop>();
            if (trophy != null) drop.m_drops.Add(new CharacterDrop.Drop { m_prefab = trophy, m_amountMin = 1, m_amountMax = 1, m_chance = 1f, m_levelMultiplier = false });
            if (feather != null) drop.m_drops.Add(new CharacterDrop.Drop { m_prefab = feather, m_amountMin = 3, m_amountMax = 3, m_chance = 1f, m_onePerPlayer = true, m_levelMultiplier = false });
            var plain = PrefabManager.Cache.GetPrefab<GameObject>("Feathers");
            if (plain != null) drop.m_drops.Add(new CharacterDrop.Drop { m_prefab = plain, m_amountMin = 20, m_amountMax = 30, m_chance = 1f, m_levelMultiplier = false });

            Recolour(boss, 0.6f);   // same browns as the cape
            Silence(boss);
            boss.AddComponent<EagleVoice>();
            GlowingEyes(boss);
            CreatureManager.Instance.AddCreature(new CustomCreature(boss, false));
            YggdrasilPlugin.Log.LogInfo("Hræsvelgr registered");
        }

        /// <summary>Takes out the Volture's own calls (eagles hunt in silence; it gets its own voice instead).</summary>
        private static void Silence(GameObject boss)
        {
            int n = 0;
            void Strip(EffectList l)
            {
                if (l?.m_effectPrefabs == null) return;
                var keep = l.m_effectPrefabs.Where(e => e.m_prefab == null || e.m_prefab.GetComponentInChildren<AudioSource>(true) == null).ToArray();
                n += l.m_effectPrefabs.Length - keep.Length;
                l.m_effectPrefabs = keep;
            }
            var ai = boss.GetComponent<BaseAI>();
            if (ai != null) { ai.m_idleSound = new EffectList(); ai.m_alertedEffects = new EffectList(); }
            var c = boss.GetComponent<Character>();
            Strip(c.m_deathEffects); Strip(c.m_hitEffects); Strip(c.m_critHitEffects); Strip(c.m_backstabHitEffects);
            var h = boss.GetComponent<Humanoid>();
            if (h?.m_defaultItems != null)
                foreach (var w in h.m_defaultItems)
                {
                    var sh = w.GetComponent<ItemDrop>().m_itemData.m_shared;
                    Strip(sh.m_startEffect); Strip(sh.m_triggerEffect); Strip(sh.m_trailStartEffect);
                }
            YggdrasilPlugin.Log.LogInfo($"Hræsvelgr: removed {n} Volture sounds");
        }

        // ---------------------------------------------------------------- its voice

        private static AudioClip[] _fightCalls;
        private static AudioClip _deathCry;
        private static UnityEngine.Audio.AudioMixerGroup _sfxGroup;

        private static void LoadVoice()
        {
            if (_fightCalls != null) return;
            var asm = typeof(Eagle).Assembly;
            var names = asm.GetManifestResourceNames().Where(n => n.StartsWith("Yggdrasil.Sounds.")).OrderBy(n => n).ToArray();
            _fightCalls = names.Where(n => n.Contains(".fight_")).Select(n => Wav(asm, n)).Where(x => x != null).ToArray();
            _deathCry = names.Where(n => n.EndsWith(".death.wav")).Select(n => Wav(asm, n)).FirstOrDefault();
            // Route through the game's sound-effects mixer, so the volume settings apply.
            var sfx = ZNetScene.instance?.GetPrefab("sfx_offering");
            var src = sfx != null ? sfx.GetComponentInChildren<AudioSource>(true) : null;
            _sfxGroup = src != null ? src.outputAudioMixerGroup : null;
            YggdrasilPlugin.Log.LogInfo($"Hræsvelgr voice: {_fightCalls.Length} fight calls, death cry {_deathCry != null}, mixer {(_sfxGroup != null ? _sfxGroup.name : "none")}");
        }

        /// <summary>Reads a 16-bit PCM WAV from the mod's embedded resources.</summary>
        private static AudioClip Wav(System.Reflection.Assembly asm, string name)
        {
            using (var st = asm.GetManifestResourceStream(name))
            using (var br = new System.IO.BinaryReader(st))
            {
                br.ReadBytes(12);                                   // RIFF, size, WAVE
                int channels = 1, rate = 44100;
                while (st.Position < st.Length)
                {
                    var id = new string(br.ReadChars(4));
                    int size = br.ReadInt32();
                    if (id == "fmt ")
                    {
                        br.ReadInt16(); channels = br.ReadInt16(); rate = br.ReadInt32();
                        br.ReadBytes(size - 8);
                    }
                    else if (id == "data")
                    {
                        int count = size / 2;
                        var data = new float[count];
                        for (int i = 0; i < count; i++) data[i] = br.ReadInt16() / 32768f;
                        var clip = AudioClip.Create(name.Substring("Yggdrasil.Sounds.".Length), count / channels, channels, rate, false);
                        clip.SetData(data, 0);
                        return clip;
                    }
                    else br.ReadBytes(size);
                }
            }
            return null;
        }

        private static AudioSource MakeSource(GameObject go)
        {
            var a = go.AddComponent<AudioSource>();
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = 40f;
            a.maxDistance = 500f;
            a.dopplerLevel = 0f;
            a.outputAudioMixerGroup = _sfxGroup;
            return a;
        }

        /// <summary>Silent until it fights you; then a call every few seconds. A cry when it dies.</summary>
        private class EagleVoice : MonoBehaviour
        {
            private Character _c;
            private BaseAI _ai;
            private AudioSource _src;
            private float _next;
            private bool _died;

            private void Start()
            {
                LoadVoice();
                _c = GetComponent<Character>();
                _ai = GetComponent<BaseAI>();
                _src = MakeSource(gameObject);
                _next = Time.time + 2f;
            }

            private void Update()
            {
                if (_c == null || _src == null) return;
                if (_c.GetHealth() <= 0f) { if (!_died) Die(); return; }
                if (Time.time < _next || _fightCalls == null || _fightCalls.Length == 0) return;
                _next = Time.time + Random.Range(4f, 9f);
                bool fighting = _ai != null && _ai.IsAlerted();
                if (!fighting || _src.isPlaying) return;
                _src.pitch = Random.Range(0.95f, 1.05f);
                _src.PlayOneShot(_fightCalls[Random.Range(0, _fightCalls.Length)]);
            }

            private void Die()
            {
                _died = true;
                if (_deathCry == null) return;
                var go = new GameObject("HraesvelgrDeathCry");          // outlives the body
                go.transform.position = transform.position;
                MakeSource(go).PlayOneShot(_deathCry);
                Destroy(go, _deathCry.length + 0.5f);
            }

            private void OnDestroy()
            {
                if (!_died && _c != null && _c.GetHealth() <= 0f) Die();
            }
        }

        /// <summary>Red glowing eyes: two small, unlit red spheres either side of the head bone, plus a red light.</summary>
        private static void GlowingEyes(GameObject boss)
        {
            var bones = boss.GetComponentsInChildren<Transform>(true);
            YggdrasilPlugin.Log.LogInfo("Hræsvelgr bones: " + string.Join(", ", bones.Select(b => b.name)));
            var head = bones.FirstOrDefault(b => b.name.ToLowerInvariant() == "head")
                       ?? bones.FirstOrDefault(b => b.name.ToLowerInvariant().Contains("head") && !b.name.ToLowerInvariant().Contains("end"));
            if (head == null) { YggdrasilPlugin.Log.LogWarning("Hræsvelgr: no head bone for the eyes"); return; }
            var mat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color")) { color = new Color(1f, 0.08f, 0.02f) };
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var mesh = sphere.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(sphere);
            // Eye spots in the head bone's own space (size is per unit of the unscaled bird; the whole bird is scaled).
            var lossy = head.lossyScale.x / boss.transform.lossyScale.x;
            float u = 1f / Mathf.Max(0.001f, lossy);
            foreach (var side in new[] { -1f, 1f })
            {
                var eye = new GameObject("GlowEye");
                eye.transform.SetParent(head, false);
                eye.transform.localPosition = new Vector3(side * 0.07f, 0.05f, 0.1f) * u;
                eye.transform.localScale = Vector3.one * 0.035f * u;
                eye.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = eye.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var lightGo = new GameObject("EyeGlow");
            lightGo.transform.SetParent(head, false);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.1f, 0.05f);
            l.range = 2.5f * Scale;          // lights do not scale with the bird
            l.intensity = 3f;
            YggdrasilPlugin.Log.LogInfo($"Hræsvelgr eyes on bone '{head.name}' (bone scale {lossy:F3})");
        }

        /// <summary>Remaps the Volture's colours to a sea eagle's: dark brown body, lighter brown, pale cream.</summary>
        private static void Recolour(GameObject go, float lift = 0f)
        {
            var done = new Dictionary<Texture, Texture2D>();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty("_MainTex") || mats[i].mainTexture == null) continue;
                    var src = mats[i].mainTexture;
                    if (!done.TryGetValue(src, out var tex)) done[src] = tex = EagleTexture(src, new Rect(0, 0, src.width, src.height), lift);
                    mats[i] = new Material(mats[i]) { name = mats[i].name + "_eagle", mainTexture = tex };
                    if (mats[i].HasProperty("_Color")) mats[i].color = Color.white;
                    // The feather cape has a blue metallic sheen (_MetalColor), which turned the brown greenish.
                    if (mats[i].HasProperty("_MetalColor")) mats[i].SetColor("_MetalColor", new Color(0.55f, 0.36f, 0.18f));
                }
                r.sharedMaterials = mats;
            }
        }

        private static Sprite BrownSprite(Sprite src)
        {
            if (src == null) return null;
            var r = src.textureRect;
            var t = EagleTexture(src.texture, r, 0.3f);
            return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), src.pixelsPerUnit);
        }

        /// <param name="lift">0 keeps the darks dark brown; higher lifts everything towards lighter browns
        /// (for dark sources like the black feather cape).</param>
        private static Texture2D EagleTexture(Texture src, Rect area, float lift = 0f)
        {
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            int w = Mathf.RoundToInt(area.width), hh = Mathf.RoundToInt(area.height);
            var t = new Texture2D(w, hh, TextureFormat.RGBA32, true) { name = src.name + "_eagle" };
            t.ReadPixels(new Rect(area.x, area.y, w, hh), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32();
            Color dark = new Color(0.16f, 0.10f, 0.05f), mid = new Color(0.46f, 0.30f, 0.14f), pale = new Color(0.96f, 0.92f, 0.80f);
            for (int i = 0; i < px.Length; i++)
            {
                Color c = px[i];
                float l = Mathf.Clamp01(lift + c.grayscale * 1.15f * (1f - lift * 0.6f));
                var o = l < 0.55f ? Color.Lerp(dark, mid, l / 0.55f) : Color.Lerp(mid, pale, Mathf.SmoothStep(0f, 1f, (l - 0.55f) / 0.45f));
                o.a = c.a;
                px[i] = o;
            }
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        // ---------------------------------------------------------------- the nest

        /// <summary>Finds the nest's spot on the tree (before the towers, which keep clear of it).</summary>
        internal static void FindNest(WorldTree tree, Matrix4x4 fromVanilla)
        {
            HasNest = false;
            if (tree.TreeCollider == null) return;
            var p = fromVanilla.MultiplyPoint3x4(NestVanilla);
            if (tree.TreeCollider.Raycast(new Ray(p + Vector3.up * 300f, Vector3.down), out var hit, 600f))
            {
                Nest = hit.point;
                HasNest = true;
                YggdrasilPlugin.Log.LogInfo($"Hræsvelgr's nest: ygg_tp {Nest.x:F0} {Nest.z:F0}  (height {Nest.y:F0})");
            }
            else YggdrasilPlugin.Log.LogWarning($"Hræsvelgr's nest: no tree at {p.x:F0} {p.z:F0}");
        }

        /// <summary>The nest itself: big Volture nests and straw piles, with a giant egg to make offerings at.
        /// Local, static scenery (like the plinths), rebuilt on every load.</summary>
        internal static void BuildNest()
        {
            ClearNest();
            if (!HasNest || ZNetScene.instance == null) return;
            _nestRoot = new GameObject("Yggdrasil_Nest");
            _nestRoot.transform.position = Nest;
            var rng = new System.Random(1234);
            // Four big nests stacked on the plinth, same centre, each turned 90 degrees from the one below.
            float y = Nest.y;
            for (int i = 0; i < 4; i++)
            {
                var n = Static("VoltureNest", new Vector3(Nest.x, y, Nest.z), i * 90f, 10f);
                if (n == null) break;
                var b = Bounds(n);
                float h = b.size.y > 0.5f ? b.size.y : 4f;
                if (b.size.y > 0.5f) n.transform.position += Vector3.up * (y - b.min.y);   // sit its bottom on the layer below
                YggdrasilPlugin.Log.LogInfo($"Nest layer {i}: height {b.size.y:F1} m, bottom at {y - Nest.y:F1} m");
                y += h * 0.6f;                                                   // next one overlaps a little
            }
            for (int i = 0; i < 9; i++)
            {
                float a = i * Mathf.PI * 2f / 9f + (float)rng.NextDouble() * 0.4f;
                float r = 11f + (float)rng.NextDouble() * 3f;
                Static("volture_strawpile", Nest + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), (float)rng.NextDouble() * 360f, 4f + (float)rng.NextDouble() * 2f);
            }
            var egg = Static("Pickable_VoltureEgg", new Vector3(Nest.x, y, Nest.z), 20f, 5f) ?? new GameObject("Egg");
            YggdrasilPlugin.Log.LogInfo($"Nest built: top of the nests at height {y - Nest.y:F1} m above the plinth");
            if (egg.GetComponentInChildren<Collider>() == null) { var sc = egg.AddComponent<SphereCollider>(); sc.radius = 0.4f; }
            egg.AddComponent<NestEgg>();
        }

        /// <summary>World bounds from the meshes themselves (renderer bounds can be empty on fresh, stripped clones).</summary>
        private static Bounds Bounds(GameObject go)
        {
            bool any = false;
            var b = new Bounds(go.transform.position, Vector3.zero);
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                    var w = mf.transform.TransformPoint(corner);
                    if (any) b.Encapsulate(w); else { b = new Bounds(w, Vector3.zero); any = true; }
                }
            }
            return b;
        }

        internal static void ClearNest()
        {
            if (_nestRoot != null) Object.Destroy(_nestRoot);
            _nestRoot = null;
        }

        internal static bool IsNest(Collider c) => _nestRoot != null && c != null && c.transform.IsChildOf(_nestRoot.transform);

        private static GameObject Static(string prefab, Vector3 pos, float yaw, float scale)
        {
            var p = ZNetScene.instance.GetPrefab(prefab);
            if (p == null) { YggdrasilPlugin.Log.LogWarning($"Nest: no {prefab}"); return null; }
            ZNetView.m_forceDisableInit = true;
            GameObject go;
            try { go = Object.Instantiate(p, pos, Quaternion.Euler(0f, yaw, 0f), _nestRoot.transform); }
            finally { ZNetView.m_forceDisableInit = false; }
            go.transform.localScale = Vector3.one * scale;
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
            return go;
        }

        internal static bool BossNear()
        {
            return Character.GetAllCharacters().Any(c => c != null && !c.IsDead() && Utils.GetPrefabName(c.gameObject) == BossName
                                                         && (c.transform.position - Nest).sqrMagnitude < 800f * 800f);
        }

        internal static void SpawnBoss()
        {
            var prefab = ZNetScene.instance.GetPrefab(BossName);
            if (prefab == null) { YggdrasilPlugin.Log.LogWarning("Hræsvelgr prefab missing"); return; }
            Object.Instantiate(prefab, Nest + new Vector3(0f, 60f, 40f), Quaternion.identity);
            MessageHud.instance?.ShowMessage(MessageHud.MessageType.Center, "The wind rises...");
        }

        /// <summary>The giant egg in the nest: offer Volture eggs to call Hræsvelgr; after it is beaten, take its power.</summary>
        private class NestEgg : MonoBehaviour, Hoverable, Interactable
        {
            public string GetHoverName() => "Hræsvelgr's nest";
            public float GetHoverOffset() => 0f;

            public string GetHoverText()
            {
                var s = "Hræsvelgr's nest\n[<color=yellow><b>1-8</b></color>] Offer " + EggsNeeded + " Volture eggs";
                if (ZoneSystem.instance != null && ZoneSystem.instance.GetGlobalKey(DefeatedKey))
                    s += "\n[<color=yellow><b>E</b></color>] Take Hræsvelgr's power";
                return s;
            }

            public bool Interact(Humanoid user, bool hold, bool alt)
            {
                if (hold || !(user is Player p)) return false;
                if (ZoneSystem.instance == null || !ZoneSystem.instance.GetGlobalKey(DefeatedKey))
                {
                    p.Message(MessageHud.MessageType.Center, "Offer " + EggsNeeded + " Volture eggs to call the eagle");
                    return false;
                }
                p.SetGuardianPower(PowerName);
                TakePowerEffects(transform.position, p);
                p.Message(MessageHud.MessageType.Center, "Hræsvelgr's power is yours");
                return true;
            }

            public bool UseItem(Humanoid user, ItemDrop.ItemData item)
            {
                if (!(user is Player p)) return false;
                if (item?.m_dropPrefab == null || item.m_dropPrefab.name != "VoltureEgg")
                {
                    p.Message(MessageHud.MessageType.Center, "The nest wants Volture eggs");
                    return true;
                }
                var inv = p.GetInventory();
                if (inv.CountItems(item.m_shared.m_name) < EggsNeeded)
                {
                    p.Message(MessageHud.MessageType.Center, "You need " + EggsNeeded + " Volture eggs");
                    return true;
                }
                if (BossNear())
                {
                    p.Message(MessageHud.MessageType.Center, "Hræsvelgr is already here");
                    return true;
                }
                inv.RemoveItem(item.m_shared.m_name, EggsNeeded);
                SpawnBoss();
                return true;
            }
        }
    }
}
