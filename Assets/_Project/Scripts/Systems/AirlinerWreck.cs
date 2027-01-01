using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 시작 섬 해안의 폭발한 여객기 잔해. 시각 파츠 + 걸어 들어갈 수 있는 충돌 모델 + 연기를
    /// 만들고, 1회 한정 비상 물자 수색(TrySearch)을 제공한다. 수색은 InteractionController가
    /// 부르고 프롬프트는 InteractionPromptUI가 HasSalvage로 판정한다.
    /// WorldMapManager가 AddComponent로 붙이며, 인스펙터에서 채울 필드는 없다.
    ///
    /// 경비행기 잔해(AircraftWreck)와 달리 형태를 절차 메시로 조립하지 않는다 - 여객기는 실물 OBJ
    /// (Models/airliner_wreck_a, `o` 오브젝트 8개)가 있고, 정점이 전부 잔해 로컬 미터 좌표로
    /// 구워져 있어 파츠는 예외 없이 위치 0 · 회전 identity · 스케일 1로 붙는다
    /// (호출부에서 회전/스케일을 다시 주면 "메시를 바꿨는데 호출부 스케일이 그대로여서 찌그러진"
    /// 과거 사고를 반복하게 된다 - ResourceVisualLibrary 주석 참고).
    /// </summary>
    public class AirlinerWreck : MonoBehaviour
    {
        /// <summary>
        /// OBJ의 `o` 오브젝트 이름과 메시 이름 매칭 키. 순서는 아래 색/머티리얼 표와 일대일이다.
        /// </summary>
        private static readonly string[] PartMeshNames =
        {
            "airliner_hull",   // 겉면 전부(그림 airliner_skin)
            "airliner_dark",   // 바닥·엔진 속·부러진 쇠
            "airliner_inner",  // 절단부의 안쪽 벽·뼈대
            "airliner_window", // 유리
            "airliner_soot",   // 지면 그을음
            "airliner_trim",   // 객실의 밝은 벽판·짐칸·머리받침 덮개
            "airliner_seat",   // 좌석 천
            "airliner_carpet", // 바닥 깔개·벽 아랫단
        };

        /// <summary>
        /// 공유 메시 캐시. 잔해는 월드에 하나뿐이지만 도메인 리로드로 비워져도 아래 프로브가
        /// 자연히 다시 채우므로(래치 없음) 별도 복구 코드가 필요 없다.
        /// </summary>
        private static readonly Mesh[] partMeshes = new Mesh[PartMeshNames.Length];

        /// <summary>
        /// [실사고 0.2.13] Unity 6.5 OBJ 임포터는 `o` 오브젝트 5개를 **"default" 메시 한 장의
        /// 서브메시 5개**로 합쳐 온다(진단 덤프: "MeshFilter 1개 [default/default]"). 이때는
        /// 렌더러 하나에 머티리얼 5장을 배열로 주면 파츠별 색이 살아난다 - 대나무/야자수의
        /// subMeshCount>=2 분기(IslandResourceSpawner.Visuals.cs:349, Vegetation.cs:1052)와 같은 규칙.
        /// 이름별 개별 메시(예전 임포터 동작)와 병합 메시 둘 다 지원한다.
        /// </summary>
        private static Mesh mergedMesh;

        /// <summary>프레임당 1회 프로브 가드(TryGetBambooModel과 같은 규칙). -1 = 아직 프로브 안 함.</summary>
        private static int probeFrame = -1;

        /// <summary>프로브 시도 횟수. 진단 경고(아래) 발화 시점 판정용 - 도메인 리로드로 초기화돼도 무해.</summary>
        private static int probeAttempts = 0;

        /// <summary>진단 경고를 이미 냈는지(스팸 방지). 실사고 추적용 - 원인이 잡히면 이 진단은 유지비 0이다.</summary>
        private static bool probeWarned = false;

        /// <summary>
        /// 도메인 리로드를 끈 플레이 모드에서 static 캐시/래치가 이전 실행의 값을 들고
        /// 시작하지 않게 초기 상태로 되돌린다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticCache()
        {
            System.Array.Clear(partMeshes, 0, partMeshes.Length);
            mergedMesh = null;
            probeFrame = -1;
            probeAttempts = 0;
            probeWarned = false;
            skin = null;
            trim = null;
            foil = null;
            Side = -1f;
        }

        /// <summary>
        /// 콜라이더/연기 위치의 정렬 오프셋. 모델 빌드 단계에서 파츠 배치 좌표(로컬)를 최종 메시
        /// 좌표로 옮기며 생긴 값이라, 명세의 로컬 center에 이 값을 더해야 메시와 정확히 겹친다.
        /// v2 모델(실물급 37×9.6×39m, v3도 같은 오프셋을 상수로 지킨다) 재제작으로 값이 갱신됐다 - 메시를 다시 구우면 이 값과
        /// 콜라이더 표도 같이 갱신해야 한다.
        /// </summary>
        private static readonly Vector3 AlignOffset = new Vector3(2.8246f, 0f, -2.8362f);

        /// <summary>
        /// 화면에 보이는 잔해의 좌우. 아래 표의 좌표는 모델 파일 기준인데 Unity의 OBJ 임포터는 X를 뒤집으므로,
        /// 뒤집혔으면 -1이고 충돌 상자, 수거 지점, 연기의 X를 함께 뒤집는다. 예전에는 뒤집지 않아서 보이는 동체와
        /// 충돌 상자가 5.6m 어긋나, 동체를 뚫고 지나가고 빈 땅에서 막혔다.
        /// 떨어져 나간 왼쪽 날개 때문에 파일의 잔해는 -X로 치우쳐 있다(OpeningSequence와 같은 판정).
        /// </summary>
        public static float Side { get; private set; } = -1f;

        /// <summary>시각+콜라이더+연기를 이미 만들었는지(1회 빌드 가드). 시각 전용이라 세이브와 무관하다.</summary>
        private bool built = false;

        // Resources.Load 계열은 필드 초기화식/생성자에서 부르면 안 된다(생성자 시점이라 null이 온다 -
        // AGENT_BRIEF 4장). 그래서 로드는 전부 Start/Update에서만 시도한다.
        private void Start()
        {
            TryBuild();
        }

        /// <summary>
        /// 모델이 아직 로드되지 않았으면 로드될 때까지 매 프레임 재시도한다. 실패를 latch하면
        /// (에셋 임포트가 한 프레임 늦는 에디터 상황 등에서) 잔해가 영영 빈 껍데기로 남는다.
        /// 빌드가 끝나면 더 할 일이 없으므로 컴포넌트를 꺼서 Update 비용을 없앤다.
        /// </summary>
        private void Update()
        {
            TryBuild();
        }

        private void TryBuild()
        {
            if (built)
            {
                enabled = false;
                return;
            }

            if (!TryLoadMeshes())
                return;

            built = true;
            enabled = false;
            Mesh whole = mergedMesh != null ? mergedMesh : partMeshes[0];
            Side = whole.bounds.center.x <= 0f ? 1f : -1f;

            var root = new GameObject("AirlinerWreckVisual");
            root.transform.SetParent(transform, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one; // 균등 스케일 = 자식이 회전해도 전단이 없다

            BuildVisualParts(root.transform);
            BuildColliders(root.transform);
            BuildSalvagePoints(root.transform);
            BuildCabinFinds(root.transform);
            ApplyRestored();
            BuildSmoke(root.transform);

            // 빌드 확인 로그(정보 수준 - 스모크 경고 집계에 잡히지 않는다). 실사고 0.2.13
            // "여객기가 없어" 추적에서 경고로 썼다가 원인(임포터 병합) 확정 후 강등했다.
            Debug.Log("[AirlinerWreck] 시각 빌드 완료 @ " + transform.position
                + " yaw " + transform.eulerAngles.y.ToString("F0")
                + (mergedMesh != null ? " (병합 메시 sub" + mergedMesh.subMeshCount + ")" : " (개별 메시)"));
        }

        /// <summary>
        /// OBJ에서 `o` 오브젝트의 공유 메시를 이름으로 꺼낸다. 다 채워져 있으면 즉시 true.
        /// 프로브는 프레임당 1회만 한다(가드가 없으면 로드 실패가 지속되는 동안 매 프레임
        /// LoadAll이 불린다). 실패를 영구 캐시하지 않으므로 도메인 리로드 후에도 자연 복구된다.
        /// </summary>
        private static bool TryLoadMeshes()
        {
            bool anyMissing = ResourceVisualLibrary.AnyPartMissing(partMeshes);

            if (anyMissing && probeFrame != Time.frameCount)
            {
                probeFrame = Time.frameCount;
                probeAttempts++;

                // 로드는 반드시 Load<GameObject> + GetComponentsInChildren<MeshFilter> 경로다.
                // 실사고(0.2.14 검증에서 발견): Resources.LoadAll<Mesh>(파일 경로)는 이 프로젝트의
                // 모델 에셋에서 **빈 배열**을 돌려줘 잔해가 영영 안 만들어졌다. 검증된 로더
                // (ResourceVisualLibrary.TryLoadMultiPartModel)만 쓴다.
                ResourceVisualLibrary.TryLoadMultiPartModel("Models/airliner_wreck_a",
                    PartMeshNames, partMeshes, ref mergedMesh);
            }

            // 전부 있어야 빌드한다 - 같은 OBJ의 서브에셋이라 일부만 로드되는 상황은 임포트가
            // 아직 끝나지 않았다는 뜻이고, 반쪽짜리 잔해를 만들었다가 다시 지우는 것보다 한 프레임
            // 더 기다리는 쪽이 싸다(판정은 ResourceVisualLibrary와 공용).
            bool complete = ResourceVisualLibrary.IsMultiPartModelComplete(mergedMesh, partMeshes);

            // 진단(실사고 추적): 프로브 300회(에디터 기준 약 5초)가 지나도 5장이 안 모이면 원인을
            // 한 번만 자세히 남긴다. 사용자 보고 "여객기가 없어"의 원인 후보는 (a) 프리팹 로드 실패
            // (b) 임포터가 o 오브젝트를 합침/이름 변경 (c) 일부 파츠 누락 - 아래 덤프가 셋을 가른다.
            if (!complete && !probeWarned && probeAttempts >= 300)
            {
                probeWarned = true;
                var prefabDump = Resources.Load<GameObject>("Models/airliner_wreck_a");
                if (prefabDump == null)
                {
                    Debug.LogWarning("[AirlinerWreck] 진단: Resources.Load<GameObject>(Models/airliner_wreck_a)가 null - 에셋 경로/임포트 문제.");
                }
                else
                {
                    var fs = prefabDump.GetComponentsInChildren<MeshFilter>(true);
                    var sb = new System.Text.StringBuilder();
                    sb.Append("[AirlinerWreck] 진단: 프리팹은 로드됨, MeshFilter ").Append(fs.Length).Append("개 [");
                    for (int m = 0; m < fs.Length; m++)
                    {
                        Mesh mm = fs[m] != null ? fs[m].sharedMesh : null;
                        // 주의: isReadable=0 메시라 triangles 접근은 에러 로그를 낸다 - 서브메시 수만 본다.
                        sb.Append(fs[m] != null ? fs[m].gameObject.name : "?")
                          .Append('/').Append(mm != null ? mm.name : "null")
                          .Append("/sub").Append(mm != null ? mm.subMeshCount : 0).Append("; ");
                    }
                    sb.Append("] merged=").Append(mergedMesh != null ? "O" : "X").Append(" 매칭된 파츠: ");
                    for (int i = 0; i < partMeshes.Length; i++)
                        sb.Append(PartMeshNames[i]).Append('=').Append(partMeshes[i] != null ? "O" : "X").Append(' ');
                    Debug.LogWarning(sb.ToString());
                }
            }
            return complete;
        }

        private static Material skin;
        private static Material trim;
        private static Material foil;

        /// <summary>모델 파일의 좌표를 화면에 보이는 쪽에 맞춘다.</summary>
        private static Vector3 Place(Vector3 fileLocal)
        {
            Vector3 p = fileLocal + AlignOffset;
            return new Vector3(p.x * Side, p.y, p.z);
        }

        /// <summary>좌우가 뒤집히면 앞뒤축과 위축 둘레의 회전도 반대가 된다.</summary>
        private static Quaternion Turn(Quaternion fileRotation)
        {
            return Side > 0f ? fileRotation : new Quaternion(fileRotation.x, -fileRotation.y, -fileRotation.z, fileRotation.w);
        }

        private static void BuildVisualParts(Transform root)
        {
            // 흰 동체, 빨간 띠, 창틀, 그을음은 겉면 그림 한 장에 있다(Tools/textures/make_airliner.py).
            if (skin == null)
                skin = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, "airliner_skin", Vector2.one, 0f, 0.28f);
            // 객실 벽판은 살짝 바랜 아이보리 플라스틱. 금속 무늬는 시멘트 벽, 구름 무늬는 대리석처럼 보인다.
            if (trim == null)
                trim = BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.90f, 0.87f, 0.80f), "cabin_panel", Vector2.one, 0f, 0.30f);
            Color dark = new Color(0.24f, 0.26f, 0.28f);   // 엔진·파편·절단면
            Color inner = new Color(0.50f, 0.51f, 0.43f);  // 안쪽 벽과 뼈대의 바탕칠
            Color window = new Color(0.08f, 0.10f, 0.13f); // 창
            Color soot = new Color(0.05f, 0.05f, 0.05f);   // 지면 그을음

            // 겉면 말고는 월드 공유 캐시에서 받는다(여기서 새로 만들지 않는다 - CreateMeshPart 주석).
            Material[] materials =
            {
                skin,
                ResourceVisualLibrary.GetMaterial(dark, "metal"),
                ResourceVisualLibrary.GetMaterial(inner, "metal"),
                ResourceVisualLibrary.GetMaterial(window, "noise"),
                ResourceVisualLibrary.GetMaterial(soot, "noise"),
                trim,
                ResourceVisualLibrary.GetMaterial(new Color(0.13f, 0.21f, 0.40f), "noise"), // 좌석 천
                ResourceVisualLibrary.GetMaterial(new Color(0.27f, 0.28f, 0.32f), "noise"), // 깔개
            };

            // 병합 임포트 경로면 렌더러 하나 + 머티리얼 배열, 아니면 파트별 렌더러 하나씩.
            // 서브메시 순서는 OBJ의 `o` 순서(hull, dark, inner, window, soot, trim, seat, carpet)를 따른다 -
            // airliner.py의 objs 순서가 그 근거다.
            ResourceVisualLibrary.BuildMultiPartVisual(root, "airliner_body", mergedMesh,
                PartMeshNames, partMeshes, materials);
        }

        /// <summary>
        /// 몸이 부딪히는 곳. 동체, 기수, 꼬리, 날개, 엔진, 좌석 줄, 입구의 경사판은 보이는 모델과 함께 굽는 충돌 모델
        /// (Models/airliner_wreck_col, airliner.py) 하나로 막는다. 상자로 흉내 내던 때는 둥근 동체 밖으로 상자 모서리가
        /// 튀어나와 빈 곳에서 걸렸고, 기수 옆과 꼬리날개는 그대로 뚫고 지나갔다.
        /// 객실 바닥은 평평하므로 상자로 둔다. 촬영 도구가 두 바닥의 이름과 크기로 객실의 자리를 안다.
        /// </summary>
        private static void BuildColliders(Transform root)
        {
            // 윗면이 보이는 바닥(기체 기준 y 0.95)과 같고, 둥근 동체 밖으로 나오지 않는 폭과 두께다.
            AddFloor(root, "cabin_floor_front", FrontFrame, Vector3.zero, 2.2f, 16.1f);
            AddFloor(root, "cabin_floor_rear", RearFrame, RearOffset, -10.25f, -1.2f);

            Mesh solid = BuildPieceModels.LoadMesh("Models/airliner_wreck_col");
            if (solid == null)
            {
                Debug.LogWarning("[AirlinerWreck] 충돌 모델(Models/airliner_wreck_col)을 찾지 못해 동체를 뚫고 지나갈 수 있다.");
                return;
            }
            var body = new GameObject("airliner_collision");
            body.transform.SetParent(root, false);
            body.AddComponent<MeshCollider>().sharedMesh = solid;
        }

        // 두 동강 난 동체가 놓인 모습. airliner.py의 FRONT, REAR와 같다.
        private static readonly Quaternion FrontFrame = Quaternion.Euler(0f, 0f, 2f);
        private static readonly Quaternion RearFrame = Quaternion.Euler(0f, 24f, -4f);
        private static readonly Vector3 RearOffset = new Vector3(-4.2f, 0f, 0f);

        private static void AddFloor(Transform parent, string name, Quaternion frame, Vector3 offset, float back, float front)
        {
            AddBoxCollider(parent, name, offset + frame * new Vector3(0f, 0.875f, (back + front) * 0.5f),
                new Vector3(2.9f, 0.15f, front - back), frame);
        }

        /// <summary>명세의 로컬 center에 AlignOffset을 더해 메시 좌표로 옮긴 뒤 자식 박스를 하나 붙인다.</summary>
        private static void AddBoxCollider(Transform parent, string name, Vector3 localCenter, Vector3 size,
            Quaternion localRotation)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Place(localCenter);
            go.transform.localRotation = Turn(localRotation);
            go.transform.localScale = Vector3.one;

            var box = go.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = size;
            box.isTrigger = false;
        }

        // ---------------------------------------------------------------------------------------
        // 객실 내부 부품 수거 지점 (경비행기 수리 엔딩 재료 파밍 흐름)
        // ---------------------------------------------------------------------------------------

        /// <summary>
        /// 수거 지점 6곳을 만든다. 좌표 규칙은 콜라이더와 동일하다 - **명세 로컬값 + AlignOffset**.
        /// 객실 내부 지점은 바닥판 윗면 y=0.95 위에 얹는다(콜라이더 center y = 0.95 + 상자높이/2).
        ///
        /// 후방 객실의 점은 후방 동체 기준 좌표에 RearFrame과 RearOffset을 적용한다.
        /// 통로는 가운데에서 좌우 0.7m를 비운다. 지점을 옮기거나 더하면 airliner.py의 taken도 맞춰 좌석을 비울 것.
        /// rng는 소비하지 않는다 - 위치·지급물 전부 고정 상수다.
        ///
        /// 지급 아이템 이름은 전부 ItemDataRegistry 실재 확인 완료(Item_엔진부품/금속조각/천조각/
        /// 비상식량/생수/연료.asset). 특히 엔진부품·연료·금속조각은 씬의 AircraftRepairSystem
        /// requiredMaterials(엔진부품 2·금속조각 6·연료 3·노끈 4, GUID 대조로 확인)와 같은
        /// 에셋이라 이 지점들이 실제로 경비행기 수리 엔딩 재료를 준다.
        /// </summary>
        private static void BuildSalvagePoints(Transform root)
        {
            // 시각 파츠용 공유 머티리얼(파츠마다 새로 만들면 SRP 배처가 죽는다 - StructureVisualBuilder 주석).
            Material slate = ResourceVisualLibrary.GetMaterial(new Color(0.24f, 0.26f, 0.28f), "metal");   // 어두운 기체 내장재
            Material charcoal = ResourceVisualLibrary.GetMaterial(new Color(0.13f, 0.14f, 0.15f), "metal"); // 그을린 부품
            Material fabric = ResourceVisualLibrary.GetMaterial(new Color(0.24f, 0.19f, 0.16f), "noise");   // 탄 좌석 천

            // 1) 조종석 계기판 - 전방 객실 맨 앞(z=16, nose_block 앞면 17.5 직전), 바닥 y=0.95 위.
            var cockpit = AddSalvagePoint(root, "salvage_cockpit_console", "조종석 계기판",
                new Vector3(0f, 1.30f, 16.0f), new Vector3(1.0f, 0.7f, 0.6f), Quaternion.identity,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("엔진부품", 1),
                    new AirlinerSalvagePoint.LootEntry("금속조각", 1),
                    new AirlinerSalvagePoint.LootEntry("금 간 유리알", 1),
                    new AirlinerSalvagePoint.LootEntry("가는 구리선", 1),
                });
            StructureVisualBuilder.CreateVisualPart(cockpit, "console_body", PrimitiveType.Cube,
                new Vector3(0f, -0.10f, 0f), new Vector3(0.9f, 0.45f, 0.5f), slate);
            StructureVisualBuilder.CreateVisualPart(cockpit, "console_panel", PrimitiveType.Cube,
                new Vector3(0f, 0.25f, -0.15f), new Vector3(0.85f, 0.35f, 0.08f), charcoal,
                Quaternion.Euler(-35f, 0f, 0f));

            // 2) 좌석 잔해 A - 전방 객실 z=11 왼쪽 벽 쪽. 통로(좌우 0.7m)로 나오지 않는다.
            var seatA = AddSalvagePoint(root, "salvage_seat_wreck_a", "좌석 잔해",
                new Vector3(-1.15f, 1.35f, 11.0f), new Vector3(0.8f, 0.8f, 0.8f), Quaternion.identity,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("천조각", 2),
                });
            AddTornSeats(seatA, fabric, Quaternion.Euler(0f, 24f, 0f));

            // 3) 좌석 잔해 B - 전방 객실 z=6 오른쪽. 등받이가 뜯겨 넘어진 형태(회전만 다르게).
            var seatB = AddSalvagePoint(root, "salvage_seat_wreck_b", "부서진 좌석",
                new Vector3(1.15f, 1.35f, 6.0f), new Vector3(0.8f, 0.8f, 0.8f), Quaternion.identity,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("천조각", 1),
                    new AirlinerSalvagePoint.LootEntry("금속조각", 1),
                });
            AddTornSeats(seatB, fabric, Quaternion.Euler(0f, 158f, 0f));

            // 4) 갤리 카트 - 후방 객실, 통로에서 비켜 벽에 붙였다.
            var galley = AddSalvagePoint(root, "salvage_galley_cart", "갤리 카트",
                RearOffset + RearFrame * new Vector3(1.10f, 1.42f, -3.0f), new Vector3(0.7f, 1.0f, 0.7f), RearFrame,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("비상식량", 2),
                    new AirlinerSalvagePoint.LootEntry("생수", 2),
                });
            // 통로 쪽(+Z, -X)으로 서랍 줄이 보이는 은색 배식 수레
            Material steel = ResourceVisualLibrary.GetMaterial(new Color(0.62f, 0.64f, 0.66f), "metal");
            StructureVisualBuilder.CreateVisualPart(galley, "cart_body", PrimitiveType.Cube,
                new Vector3(0f, -0.03f, 0f), new Vector3(0.44f, 0.86f, 0.6f), steel);
            StructureVisualBuilder.CreateVisualPart(galley, "cart_top", PrimitiveType.Cube,
                new Vector3(0f, 0.415f, 0f), new Vector3(0.48f, 0.03f, 0.64f), slate);
            for (int i = 0; i < 4; i++)
            {
                StructureVisualBuilder.CreateVisualPart(galley, "cart_seam", PrimitiveType.Cube,
                    new Vector3(0f, -0.30f + i * 0.19f, 0f), new Vector3(0.45f, 0.012f, 0.61f), charcoal);
            }
            StructureVisualBuilder.CreateVisualPart(galley, "cart_handle", PrimitiveType.Cylinder,
                new Vector3(0f, 0.35f, 0.33f), new Vector3(0.03f, 0.18f, 0.03f), charcoal,
                Quaternion.Euler(0f, 0f, 90f));

            // 5) 수하물 더미 - 후방 객실, 왼쪽 벽 쪽.
            var luggage = AddSalvagePoint(root, "salvage_luggage_pile", "수하물 더미",
                RearOffset + RearFrame * new Vector3(-1.10f, 1.30f, -9.0f), new Vector3(0.78f, 0.7f, 0.9f), RearFrame,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("금속조각", 2),
                    new AirlinerSalvagePoint.LootEntry("연료", 1),
                });
            StructureVisualBuilder.CreateVisualPart(luggage, "case_bottom", PrimitiveType.Cube,
                new Vector3(0f, -0.18f, 0f), new Vector3(0.74f, 0.35f, 0.8f), charcoal);
            StructureVisualBuilder.CreateVisualPart(luggage, "case_top", PrimitiveType.Cube,
                new Vector3(0.05f, 0.14f, 0.05f), new Vector3(0.55f, 0.3f, 0.45f), fabric,
                Quaternion.Euler(0f, 18f, -6f));

            // 6) 뜯긴 엔진 내부 - 외부 지상. engine_torn (-4.3, 0.95, 4.6)·yaw 50의 후단(엔진 프레임
            //    z=-2.2, 반길이 1.9 바깥)에 둬서 엔진 콜라이더에 가려지지 않고 직접 조준된다.
            //    객실 바닥이 아니라 지면(y=0) 위라 center y = 상자높이/2.
            var engine = AddSalvagePoint(root, "salvage_engine_open", "뜯긴 엔진 내부",
                new Vector3(-6.0f, 0.45f, 3.2f), new Vector3(0.66f, 0.9f, 0.66f), Quaternion.Euler(0f, 50f, 0f),
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("엔진부품", 1),
                    new AirlinerSalvagePoint.LootEntry("금속조각", 2),
                });
            StructureVisualBuilder.CreateVisualPart(engine, "engine_drum", PrimitiveType.Cylinder,
                new Vector3(0f, -0.15f, 0f), new Vector3(0.5f, 0.25f, 0.5f), charcoal,
                Quaternion.Euler(90f, 0f, 0f));
            StructureVisualBuilder.CreateVisualPart(engine, "engine_chunk", PrimitiveType.Cube,
                new Vector3(0.1f, -0.2f, 0.1f), new Vector3(0.35f, 0.25f, 0.3f), slate,
                Quaternion.Euler(0f, 30f, 0f));
        }

        /// <summary>
        /// 객실 벽 쪽에 흩어진 작은 물건들. 통로 가운데 0.70m 안에는 충돌을 두지 않는다(몸 반지름 0.5m).
        /// 처음부터 쓰는 물건 사이에 쓸모를 알 수 없는 재료를 섞는다. 그 재료는 이마등과 잠수 호흡기를 딱 하나씩
        /// 만들 만큼만 나온다(SecretRecipes). 개수를 바꾸면 Recipe_이마등, Recipe_잠수호흡기도 함께 맞출 것.
        /// </summary>
        private static void BuildCabinFinds(Transform root)
        {
            Material white = ResourceVisualLibrary.GetMaterial(new Color(0.82f, 0.81f, 0.76f), "noise");
            Material red = ResourceVisualLibrary.GetMaterial(new Color(0.66f, 0.13f, 0.11f), "noise");
            Material yellow = ResourceVisualLibrary.GetMaterial(new Color(0.85f, 0.62f, 0.12f), "noise");
            Material hose = ResourceVisualLibrary.GetMaterial(new Color(0.55f, 0.58f, 0.58f), "noise");
            Material steel = ResourceVisualLibrary.GetMaterial(new Color(0.66f, 0.69f, 0.73f), "metal");
            if (foil == null) // 무늬 없이 매끈해야 은박으로 보인다. 금속성을 다 올리면 어두운 객실에서 까맣게 죽는다.
                foil = BuildPieceVisualBuilder.CreateSurfaceMaterial(new Color(0.93f, 0.95f, 0.98f), "foil", Vector2.one, 0.45f, 0.78f);
            Material canvas = ResourceVisualLibrary.GetMaterial(new Color(0.96f, 0.42f, 0.06f), "noise");
            Material copper = ResourceVisualLibrary.GetMaterial(new Color(0.72f, 0.40f, 0.20f), "metal");

            // 1) 구급함 - 앞 객실 왼쪽 벽 밑, 뚜껑이 열린 채 떨어져 있다.
            var aid = AddSalvagePoint(root, "salvage_first_aid", "구급함",
                new Vector3(-1.25f, 1.14f, 2.90f), new Vector3(0.5f, 0.44f, 0.6f), Quaternion.identity,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("붕대", 2),
                    new AirlinerSalvagePoint.LootEntry("해독제", 1),
                    new AirlinerSalvagePoint.LootEntry("부목", 1),
                });
            AddFindPart(aid, "aid_case", PrimitiveType.Cube,
                new Vector3(0f, -0.11f, 0f), new Vector3(0.34f, 0.2f, 0.46f), white);
            AddFindPart(aid, "aid_lid", PrimitiveType.Cube,
                new Vector3(-0.17f, 0.1f, 0f), new Vector3(0.04f, 0.34f, 0.46f), white,
                Quaternion.Euler(0f, 0f, 14f));
            AddFindPart(aid, "aid_cross", PrimitiveType.Cube,
                new Vector3(-0.145f, 0.1f, 0f), new Vector3(0.02f, 0.2f, 0.06f), red,
                Quaternion.Euler(0f, 0f, 14f));
            AddFindPart(aid, "aid_cross", PrimitiveType.Cube,
                new Vector3(-0.145f, 0.1f, 0f), new Vector3(0.02f, 0.06f, 0.2f), red,
                Quaternion.Euler(0f, 0f, 14f));
            AddFindPart(aid, "aid_roll", PrimitiveType.Cylinder,
                new Vector3(0.03f, 0.02f, 0.1f), new Vector3(0.09f, 0.06f, 0.09f), white,
                Quaternion.Euler(0f, 0f, 90f));

            // 2) 떨어진 산소마스크 - 앞 객실 왼쪽, 짐칸 밑에서 주름진 관에 매달려 늘어져 있다.
            var mask = AddSalvagePoint(root, "salvage_oxygen_mask", "떨어진 산소마스크",
                new Vector3(-1.20f, 2.00f, 5.50f), new Vector3(0.5f, 1.5f, 0.6f), Quaternion.identity,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("노끈", 1),
                    new AirlinerSalvagePoint.LootEntry("주름진 고무관", 1),
                });
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -0.13f : 0.14f;
                float drop = i == 0 ? 0f : 0.22f;
                AddFindPart(mask, "mask_hose", PrimitiveType.Cylinder,
                    new Vector3(0f, 0.24f + drop * 0.5f, side), new Vector3(0.028f, 0.56f - drop * 0.5f, 0.028f), hose);
                AddFindPart(mask, "mask_cup", PrimitiveType.Cylinder,
                    new Vector3(0f, -0.36f + drop, side), new Vector3(0.13f, 0.055f, 0.13f), yellow);
                AddFindPart(mask, "mask_bag", PrimitiveType.Sphere,
                    new Vector3(0f, -0.49f + drop, side), new Vector3(0.11f, 0.2f, 0.06f), white);
            }

            // 3) 구겨진 은빛 담요 - 뒤 객실 왼쪽 벽 밑.
            var blanket = AddSalvagePoint(root, "salvage_silver_blanket", "구겨진 은빛 담요",
                RearOffset + RearFrame * new Vector3(-1.05f, 1.14f, -7.3f), new Vector3(0.6f, 0.42f, 0.8f), RearFrame,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("천조각", 1),
                    new AirlinerSalvagePoint.LootEntry("은빛 얇은 막", 1),
                });
            AddFindModel(blanket, "Models/cabin_blanket_a", new[] { "blanket_foil" }, -0.19f, new[] { foil });

            // 4) 정비사 공구 주머니 - 뒤 객실 오른쪽 벽 밑.
            var pouch = AddSalvagePoint(root, "salvage_tool_pouch", "정비사 공구 주머니",
                RearOffset + RearFrame * new Vector3(1.05f, 1.16f, -8.3f), new Vector3(0.6f, 0.42f, 0.7f), RearFrame,
                new AirlinerSalvagePoint.LootEntry[]
                {
                    new AirlinerSalvagePoint.LootEntry("노끈", 2),
                    new AirlinerSalvagePoint.LootEntry("부싯돌", 2),
                    new AirlinerSalvagePoint.LootEntry("가는 구리선", 1),
                });
            // 어두운 객실 구석에서도 눈에 띄도록 안전 주황색에 반사띠를 둘렀다.
            AddFindModel(pouch, "Models/cabin_toolbag_a",
                new[] { "bag_cloth", "bag_band", "tool_steel", "tool_grip", "tool_wire" }, -0.21f,
                new[] { canvas, white, steel, red, copper });
        }

        /// <summary>
        /// 작은 물건의 모델(Tools/blender/units/cabin_finds.py)을 지점 바닥에 놓는다. 좌우 뒤집힘은 임포터가 이미 했다.
        /// 모델을 못 불러오면 첫 재질의 낮은 상자로 대신해, 겨눌 것이 사라지지 않게 한다.
        /// </summary>
        private static void AddFindModel(Transform point, string path, string[] parts, float floor, Material[] materials)
        {
            var meshes = new Mesh[parts.Length];
            Mesh merged = null;
            ResourceVisualLibrary.TryLoadMultiPartModel(path, parts, meshes, ref merged);
            if (!ResourceVisualLibrary.IsMultiPartModelComplete(merged, meshes))
            {
                AddFindPart(point, "find_box", PrimitiveType.Cube, new Vector3(0f, floor + 0.08f, 0f), new Vector3(0.34f, 0.16f, 0.5f), materials[0]);
                return;
            }
            var holder = new GameObject("find_model").transform;
            holder.SetParent(point, false);
            holder.localPosition = new Vector3(0f, floor, 0f);
            ResourceVisualLibrary.BuildMultiPartVisual(holder, "find_model", merged, parts, meshes, materials);
        }

        /// <summary>작은 물건의 시각 파츠 하나. 좌표는 지점과 같은 파일 기준이라, 벽 쪽과 통로 쪽이 뒤바뀌지 않게 함께 뒤집는다.</summary>
        private static void AddFindPart(Transform point, string name, PrimitiveType shape, Vector3 position, Vector3 scale,
            Material material, Quaternion? rotation = null)
        {
            position.x *= Side;
            StructureVisualBuilder.CreateVisualPart(point, name, shape, position, scale, material, Turn(rotation ?? Quaternion.identity));
        }

        /// <summary>수거용 좌석 잔해의 겉모습. 밖에 흩어진 뜯긴 2인 좌석 모델을 작게 놓고, 못 불러오면 상자 둘로 대신한다.</summary>
        private static void AddTornSeats(Transform point, Material cloth, Quaternion rotation)
        {
            string[] parts = { "seat_cloth", "seat_frame" };
            var meshes = new Mesh[parts.Length];
            Mesh merged = null;
            ResourceVisualLibrary.TryLoadMultiPartModel("Models/crash_seats_a", parts, meshes, ref merged);
            if (!ResourceVisualLibrary.IsMultiPartModelComplete(merged, meshes))
            {
                StructureVisualBuilder.CreateVisualPart(point, "seat_base", PrimitiveType.Cube,
                    new Vector3(0f, -0.22f, 0f), new Vector3(0.7f, 0.35f, 0.6f), cloth);
                StructureVisualBuilder.CreateVisualPart(point, "seat_back", PrimitiveType.Cube,
                    new Vector3(0f, 0.10f, 0.28f), new Vector3(0.7f, 0.6f, 0.12f), cloth, Quaternion.Euler(15f, 0f, 0f));
                return;
            }
            var holder = new GameObject("torn_seats").transform;
            holder.SetParent(point, false);
            holder.localPosition = new Vector3(0f, -0.40f, 0f); // 객실 바닥
            holder.localRotation = rotation;
            holder.localScale = Vector3.one * 0.8f;
            ResourceVisualLibrary.BuildMultiPartVisual(holder, "crash_seats_a", merged, parts, meshes, new[]
            {
                cloth,
                ResourceVisualLibrary.GetMaterial(new Color(0.24f, 0.26f, 0.28f), "noise"),
            });
        }

        /// <summary>
        /// 수거 지점 하나: 명세 로컬 center + AlignOffset 위치에 BoxCollider(비트리거 - 콜라이더
        /// 15개와 같은 실제 충돌면이자 InteractionController 레이의 조준면) + AirlinerSalvagePoint를
        /// 붙인다. 시각 파츠는 호출부가 반환된 transform의 자식으로 단다(지점 회전을 그대로 상속).
        /// </summary>
        private static Transform AddSalvagePoint(Transform parent, string name, string displayName,
            Vector3 localCenter, Vector3 colliderSize, Quaternion localRotation,
            AirlinerSalvagePoint.LootEntry[] loot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Place(localCenter);
            go.transform.localRotation = Turn(localRotation);
            go.transform.localScale = Vector3.one;

            var box = go.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = colliderSize;
            box.isTrigger = false;

            var point = go.AddComponent<AirlinerSalvagePoint>();
            point.displayName = displayName;
            point.loot = loot;
            return go.transform;
        }

        /// <summary>
        /// 타다 남은 연기 3곳: 전방 절단면 + 후방 절단면 + 뜯긴 엔진. 좌표는 명세 로컬값에
        /// AlignOffset을 더해 메시 좌표로 옮긴다(콜라이더와 같은 규칙).
        /// 모닥불 연기(안전 신호)와 헷갈리지 않도록 옅고 느린 것은 CreateWreckSmoke가 보장한다
        /// (AircraftWreck 끝부분과 같은 사용법 - null 가드 후 Play).
        /// </summary>
        private static void BuildSmoke(Transform root)
        {
            AddSmoke(root, new Vector3(0.6f, 2.3f, 1.2f));    // 전방 동체 절단면
            AddSmoke(root, new Vector3(-4.21f, 2.3f, -0.76f)); // 후방 동체 절단면
            AddSmoke(root, new Vector3(-4.3f, 1.7f, 4.6f));   // 뜯긴 엔진
        }

        /// <summary>연기 하나. 좌표는 콜라이더와 같은 파일 기준 값이다.</summary>
        private static void AddSmoke(Transform root, Vector3 localPosition)
        {
            var smoke = EffectBuilder.CreateWreckSmoke(root, Place(localPosition));
            if (smoke != null)
                smoke.Play();
        }

        // ---------------------------------------------------------------------------------------
        // 수색 상호작용 (1회 한정 비상 물자)
        // ---------------------------------------------------------------------------------------

        /// <summary>
        /// 수색 지급표: (레지스트리 itemName, 개수). 이름은 전부 ItemDataRegistry에 실재하는
        /// 에셋으로 확인했다(천조각/금속조각/비상식량/생수/옥수수씨앗/토마토씨앗).
        /// 표 형식은 내부 수거 지점(AirlinerSalvagePoint.LootEntry)과 공용이다.
        /// </summary>
        private static readonly AirlinerSalvagePoint.LootEntry[] SalvageTable =
        {
            new AirlinerSalvagePoint.LootEntry("천조각", 3),
            new AirlinerSalvagePoint.LootEntry("금속조각", 3),
            new AirlinerSalvagePoint.LootEntry("비상식량", 2),
            new AirlinerSalvagePoint.LootEntry("생수", 2),
            // 승객의 짐에서 나온 씨앗 봉투. 섬에 없는 작물이라 여기서만 처음 얻고, 그 뒤로는 거둔 것에서 받는다.
            new AirlinerSalvagePoint.LootEntry("옥수수씨앗", 2),
            new AirlinerSalvagePoint.LootEntry("토마토씨앗", 2),
        };

        /// <summary>
        /// 아직 지급하지 않은 물자(아이템 1개당 항목 1개). null = 아직 수색 안 함.
        /// 인벤토리가 꽉 차 일부만 들어간 경우 넘친 아이템은 버리지 않고 여기 남아,
        /// 다음 수색에서 이어서 지급된다.
        ///
        /// 남은 개수는 WriteTo와 RestoreFrom으로 저장된다.
        /// </summary>
        private List<ItemData> pendingSalvage;

        /// <summary>아직 수색으로 얻을 물자가 남아 있는가(수색 전이면 true). InteractionPromptUI가 쓴다.</summary>
        public bool HasSalvage => pendingSalvage == null || pendingSalvage.Count > 0;

        /// <summary>
        /// 잔해에서 비상 물자를 수색한다(1회 한정). InteractionController가 부른다.
        /// DebugHud.GrantDevelopmentMaterials와 같은 패턴: 레지스트리에서 이름으로 ItemData를 찾아
        /// TryAddItem으로 넣는다(용량 존중 - 이 프로젝트는 아이템이 조용히 사라진 사고가 4번 있었다).
        /// 인벤토리가 차서 일부만 들어가면 성공(true) 처리하되, 못 넣은 아이템은 pendingSalvage에
        /// 남겨 다음 수색에서 이어받는다. 하나도 못 넣었으면 false(TryAddItem이 실패음/경고를 낸다).
        /// </summary>
        /// <returns>아이템을 하나라도 지급했으면 true.</returns>
        public bool TrySearch(MakeGame.Player.PlayerInventory inventory)
        {
            if (inventory == null)
                return false;

            if (pendingSalvage == null)
            {
                // 지급표 → ItemData 목록 전개는 내부 수거 지점과 공용 로직을 쓴다(규칙 단일 소스).
                var built = AirlinerSalvagePoint.BuildLootList(SalvageTable, "[AirlinerWreck]");
                if (built == null)
                    return false; // 레지스트리 로드 실패 - 수색 소모 없이 다음 시도에서 재시도한다.
                pendingSalvage = built;
            }

            if (pendingSalvage.Count == 0)
                return false; // 이미 다 털었다(프롬프트는 HasSalvage로 이 상태를 미리 보여준다).

            // 실패 시 TryAddItem이 실패음 + AddRejected + 경고를 스스로 낸다(추가 알림 불필요).
            int granted = AirlinerSalvagePoint.GrantPending(pendingSalvage, inventory);

            if (granted > 0)
            {
                Debug.Log("[AirlinerWreck] 잔해 수색: 물자 " + granted + "개 지급"
                    + (pendingSalvage.Count > 0 ? " (가방이 차서 " + pendingSalvage.Count + "개는 잔해에 남음)" : " 완료"));
            }
            return granted > 0;
        }

        // ---------------------------------------------------------------------------------------
        // 저장
        // ---------------------------------------------------------------------------------------

        private const string HullPointName = "salvage_hull"; // 동체 바깥 수색(pendingSalvage)의 저장 이름

        /// <summary>지금 월드의 잔해. 월드를 다시 만들면 새 잔해가 이 자리를 넘겨받는다.</summary>
        private static AirlinerWreck current;

        /// <summary>불러온 남은 개수. 모델이 늦게 로드되면 수거 지점이 생길 때까지 여기서 기다린다.</summary>
        private List<WreckLootEntry> restored;

        /// <summary>월드에 놓이는 즉시 지금의 잔해로 등록한다. 불러오기는 Start보다 먼저 값을 넘긴다.</summary>
        private void Awake()
        {
            current = this;
        }

        /// <summary>손댄 지점만 적는다. 목록에 없으면 가득 찬 지점이다.</summary>
        public static void WriteTo(List<WreckLootEntry> entries)
        {
            entries.Clear();
            if (current == null)
                return;
            if (current.restored != null) // 아직 지점이 생기기 전이면 불러온 값을 그대로 돌려준다
            {
                entries.AddRange(current.restored);
                return;
            }
            if (current.pendingSalvage != null)
                entries.Add(new WreckLootEntry { point = HullPointName, remaining = current.pendingSalvage.Count });
            foreach (AirlinerSalvagePoint point in current.GetComponentsInChildren<AirlinerSalvagePoint>(true))
            {
                if (point.RemainingCount >= 0)
                    entries.Add(new WreckLootEntry { point = point.name, remaining = point.RemainingCount });
            }
        }

        /// <summary>월드를 다시 만든 뒤에 부른다. 값은 새 잔해 하나에만 걸리므로 다음 새 게임으로 새지 않는다.</summary>
        public static void RestoreFrom(List<WreckLootEntry> entries)
        {
            if (current == null || entries == null)
                return;
            current.restored = new List<WreckLootEntry>(entries);
            if (current.built)
                current.ApplyRestored();
        }

        /// <summary>기다리던 값을 지점마다 적용한다.</summary>
        private void ApplyRestored()
        {
            if (restored == null)
                return;
            int hull = WreckLootEntry.Find(restored, HullPointName);
            if (hull >= 0)
                pendingSalvage = AirlinerSalvagePoint.BuildRemaining(SalvageTable, hull, "[AirlinerWreck]");
            foreach (AirlinerSalvagePoint point in GetComponentsInChildren<AirlinerSalvagePoint>(true))
            {
                int remaining = WreckLootEntry.Find(restored, point.name);
                if (remaining >= 0)
                    point.RestoreRemaining(remaining);
            }
            restored = null;
        }

        // BuildSalvageList는 AirlinerSalvagePoint.BuildLootList로 공용화되어 제거됐다 -
        // 지급표 전개/지급 규칙이 외부 수색과 내부 수거 지점에서 두 벌로 갈라지지 않게 한다.
    }
}
