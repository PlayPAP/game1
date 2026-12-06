using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

public class ChunkManager : MonoBehaviour
{
    [System.Serializable]
    public class OreSpawnEntry
    {
        public string oreName;
        public TileBase oreTopTile;
        public TileBase oreFrontTile;
        public Color32 oreSpeckColor = new Color32(218, 145, 72, 255);
        [Range(0.5f, 0.95f)] public float noiseThreshold = 0.72f;
        public float noiseOffset = 500f;
        public float minDistanceFromOrigin = 0f;
        public float maxDistanceFromOrigin = 0f;
    }

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Transform gridParent;
    [SerializeField] private GameObject chunkPrefab;
    [SerializeField] private GameObject droppedItemPrefab;

    [Header("Tiles & Mineable Data")]
    [SerializeField] private TileBase groundTile;
    [SerializeField] private TileBase wallTile;
    [SerializeField] private TileBase oreTile;
    [SerializeField] private TileBase wallFrontTile;
    [SerializeField] private TileBase oreFrontTile;
    [SerializeField] private List<OreSpawnEntry> oreEntries = new List<OreSpawnEntry>();
    [SerializeField] private List<TileData> mineableTileList = new List<TileData>();

    [Header("2.5D Core Keeper Style Settings")]
    [SerializeField] private float wallTopHeightOffset = 0.45f;
    [SerializeField] private Color groundBaseTint = new Color(0.78f, 0.75f, 0.72f, 1f);
    [SerializeField] private Color wallTopTint = Color.white;

    [Header("World Settings")]
    [SerializeField] private int chunkSize = 16;
    [SerializeField] private int loadRadius = 2;
    [SerializeField] private float noiseScale = 0.08f;
    [SerializeField] private int seed = 12345;

    private Tilemap groundLayer;
    private Tilemap shadowLayer;
    private Tilemap wallFrontLayer;
    private Tilemap wallTopLayer;

    private HashSet<Vector2Int> loadedChunks = new HashSet<Vector2Int>();
    private Dictionary<TileBase, TileData> tileDataLookup = new Dictionary<TileBase, TileData>();
    private Dictionary<Vector2Int, TileBase> modifiedWalls = new Dictionary<Vector2Int, TileBase>();
    private Dictionary<Vector2Int, int> currentTileHealth = new Dictionary<Vector2Int, int>();
    private Dictionary<TileBase, TileBase> oreFrontLookup = new Dictionary<TileBase, TileBase>();
    private Dictionary<Vector2Int, GameObject> placedObjects = new Dictionary<Vector2Int, GameObject>();

    private TileBase runtimeWallFrontTile;
    private TileBase runtimeOreFrontTile;
    private TileBase runtimeHardShadowTile;
    private TileBase runtimeInteriorColliderTile;

    private Vector2Int lastPlayerChunk = new Vector2Int(int.MaxValue, int.MaxValue);

    private void Awake()
    {
        foreach (TileData data in mineableTileList)
        {
            if (data != null && data.tileAsset != null && !tileDataLookup.ContainsKey(data.tileAsset))
            {
                tileDataLookup.Add(data.tileAsset, data);
            }
        }

        BuildProceduralPixelTiles();
        InitializeSharedLayers();
    }

    private void InitializeSharedLayers()
    {
        Transform parent = gridParent != null ? gridParent : transform;
        groundLayer = GetOrCreateLayer(parent, "GroundTilemap", 0, 0.5f, false);
        groundLayer.color = groundBaseTint;

        shadowLayer = GetOrCreateLayer(parent, "ShadowTilemap", 1, 0.5f, false);
        wallFrontLayer = GetOrCreateLayer(parent, "WallFrontTilemap", 2, 0.5f, true);
        wallTopLayer = GetOrCreateLayer(parent, "WallTopTilemap", 5, 0.5f + wallTopHeightOffset, false);
    }

    private Tilemap GetOrCreateLayer(Transform parent, string layerName, int sortingOrder, float anchorY, bool withCollider)
    {
        Transform tr = parent.Find(layerName);
        GameObject go = tr != null ? tr.gameObject : new GameObject(layerName);
        if (tr == null) go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;

        Tilemap tm = go.GetComponent<Tilemap>();
        if (tm == null) tm = go.AddComponent<Tilemap>();
        tm.tileAnchor = new Vector3(0.5f, anchorY, 0f);

        TilemapRenderer tmr = go.GetComponent<TilemapRenderer>();
        if (tmr == null) tmr = go.AddComponent<TilemapRenderer>();
        tmr.sortingOrder = sortingOrder;
        tmr.mode = (sortingOrder == 0 || sortingOrder == 5)
            ? TilemapRenderer.Mode.Individual
            : TilemapRenderer.Mode.Chunk;

        if (withCollider)
        {
            Rigidbody2D rb = go.GetComponent<Rigidbody2D>();
            if (rb == null) rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Static;

            TilemapCollider2D tmc = go.GetComponent<TilemapCollider2D>();
            if (tmc == null) tmc = go.AddComponent<TilemapCollider2D>();
            tmc.compositeOperation = Collider2D.CompositeOperation.Merge;

            CompositeCollider2D cc = go.GetComponent<CompositeCollider2D>();
            if (cc == null) cc = go.AddComponent<CompositeCollider2D>();
            cc.geometryType = CompositeCollider2D.GeometryType.Outlines;
            cc.edgeRadius = 0.02f;
        }

        return tm;
    }

    private void BuildProceduralPixelTiles()
    {
        runtimeHardShadowTile = CreateHardEdgeShadowTile(3);
        runtimeInteriorColliderTile = CreateInvisibleColliderTile();

        runtimeWallFrontTile = wallFrontTile != null
            ? wallFrontTile
            : CreateStratifiedFrontTile(
                new Color32(118, 122, 130, 255),
                new Color32(88, 92, 100, 255),
                new Color32(64, 67, 74, 255),
                new Color32(28, 30, 35, 255),
                false,
                default
            );

        runtimeOreFrontTile = oreFrontTile != null
            ? oreFrontTile
            : CreateStratifiedFrontTile(
                new Color32(124, 118, 112, 255),
                new Color32(92, 86, 82, 255),
                new Color32(66, 62, 60, 255),
                new Color32(28, 26, 28, 255),
                true,
                new Color32(218, 145, 72, 255)
            );

        oreFrontLookup.Clear();
        foreach (OreSpawnEntry entry in oreEntries)
        {
            if (entry.oreTopTile == null || oreFrontLookup.ContainsKey(entry.oreTopTile)) continue;

            TileBase front = entry.oreFrontTile != null
                ? entry.oreFrontTile
                : CreateFrontFromTopTile(entry.oreTopTile, entry.oreSpeckColor);

            oreFrontLookup.Add(entry.oreTopTile, front);
        }
    }

    private Tile CreateInvisibleColliderTile()
    {
        Texture2D tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.SetPixels32(new Color32[16 * 16]);
        tex.Apply();

        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f);
        Tile tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.Grid;
        return tile;
    }

    private Tile CreateHardEdgeShadowTile(int shadowPixelHeight)
    {
        Texture2D tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color32 clear = new Color32(0, 0, 0, 0);
        Color32 shadow = new Color32(16, 14, 22, 175);

        for (int y = 0; y < 16; y++)
        {
            bool isShadowRow = y >= (16 - shadowPixelHeight);
            for (int x = 0; x < 16; x++)
            {
                tex.SetPixel(x, y, isShadowRow ? shadow : clear);
            }
        }
        tex.Apply();

        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f);
        Tile tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.None;
        return tile;
    }

    private Tile CreateStratifiedFrontTile(Color32 cLight, Color32 cMid, Color32 cDark, Color32 cOutline, bool hasOreSpecks, Color32 cOre)
    {
        Texture2D tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                if (y == 0) tex.SetPixel(x, y, cOutline);
                else if (y == 7) tex.SetPixel(x, y, cLight);
                else if (y == 4 && (x % 5 != 0)) tex.SetPixel(x, y, cDark);
                else if (hasOreSpecks && IsOreSpeckPixel(x, y))
                    tex.SetPixel(x, y, cOre);
                else if (hasOreSpecks && IsOreShadowPixel(x, y))
                    tex.SetPixel(x, y, cOutline);
                else tex.SetPixel(x, y, ((x + y * 3) % 7 == 0) ? cDark : cMid);
            }
        }
        tex.Apply();

        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f);
        Tile tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        tile.colliderType = Tile.ColliderType.Grid;
        return tile;
    }

    private TileBase CreateFrontFromTopTile(TileBase topTile, Color32 fallbackOreColor)
    {
        Sprite topSprite = null;
        if (topTile is Tile standardTile)
        {
            topSprite = standardTile.sprite;
        }
        else if (topTile is RuleTile ruleTile)
        {
            topSprite = ruleTile.m_DefaultSprite;
        }
        else if (topTile is AutoTile autoTile)
        {
            topSprite = autoTile.m_DefaultSprite;
        }

        // Read/Write가 꺼져 있거나 스프라이트가 없으면 기존 폴백 타일 사용
        if (topSprite == null || topSprite.texture == null || !topSprite.texture.isReadable)
        {
            return CreateStratifiedFrontTile(
                new Color32(118, 122, 130, 255),
                new Color32(88, 92, 100, 255),
                new Color32(64, 67, 74, 255),
                new Color32(28, 30, 35, 255),
                true,
                fallbackOreColor
            );
        }

        Rect rect = topSprite.textureRect;
        int srcW = Mathf.RoundToInt(rect.width);
        int srcH = Mathf.RoundToInt(rect.height);
        int startX = Mathf.RoundToInt(rect.x);
        int startY = Mathf.RoundToInt(rect.y);

        int outSize = 64; // _x4 규격 통일 (PPU = 64)
        int visibleFrontHeight = Mathf.RoundToInt(outSize * wallTopHeightOffset); // 약 29px
        int dotScale = 4; // 64x64 기준 1도트 = 4x4px

        Texture2D tex = new Texture2D(outSize, outSize, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        for (int y = 0; y < outSize; y++)
        {
            // 도트 격자(4px 단위)로 스냅해 픽셀 일관성 유지
            int snappedY = (y / dotScale) * dotScale;
            float v = Mathf.Clamp01((float)snappedY / Mathf.Max(1, visibleFrontHeight - dotScale));
            int sampleY = startY + Mathf.Clamp(Mathf.FloorToInt(v * (srcH - 1)), 0, srcH - 1);

            for (int x = 0; x < outSize; x++)
            {
                int snappedX = (x / dotScale) * dotScale;
                float u = (float)snappedX / outSize;
                int sampleX = startX + Mathf.Clamp(Mathf.FloorToInt(u * srcW), 0, srcW - 1);

                Color baseCol = topSprite.texture.GetPixel(sampleX, sampleY);

                if (y < dotScale)
                {
                    // 최하단 1도트(4px): 바닥과 분리되는 어두운 외곽선
                    baseCol *= 0.24f;
                }
                else if (y >= visibleFrontHeight - dotScale && y < visibleFrontHeight)
                {
                    // 윗면 바로 아래 경계 1도트(4px): 살짝 밝은 상단 턱
                    baseCol *= 0.85f;
                }
                else
                {
                    // 앞면 본체: 윗면보다 어둡게 톤다운(0.65배) + 중간 가로 지층 음영
                    float shade = (snappedY == 12 && ((snappedX / dotScale) % 5 != 0)) ? 0.50f : 0.65f;
                    baseCol *= shade;
                }

                baseCol.a = 1f;
                tex.SetPixel(x, y, baseCol);
            }
        }
        tex.Apply();

        Sprite frontSprite = Sprite.Create(tex, new Rect(0, 0, outSize, outSize), new Vector2(0.5f, 0.5f), outSize);
        Tile frontTile = ScriptableObject.CreateInstance<Tile>();
        frontTile.sprite = frontSprite;
        frontTile.colliderType = Tile.ColliderType.Grid;
        return frontTile;
    }

    private bool IsOreSpeckPixel(int x, int y)
    {
        return (x == 3 && y == 3) || (x == 4 && y == 3) || (x == 4 && y == 4)
            || (x == 10 && y == 5) || (x == 11 && y == 5) || (x == 11 && y == 6);
    }

    private bool IsOreShadowPixel(int x, int y)
    {
        return (x == 3 && y == 2) || (x == 4 && y == 2)
            || (x == 10 && y == 4) || (x == 11 && y == 4);
    }

    private void Update()
    {
        if (player == null) return;

        Vector2Int currentChunk = WorldToChunkCoord(player.position);

        if (currentChunk != lastPlayerChunk)
        {
            lastPlayerChunk = currentChunk;
            UpdateChunks(currentChunk);
        }
    }

    public Vector2Int WorldToChunkCoord(Vector3 worldPos)
    {
        int x = Mathf.FloorToInt(worldPos.x / chunkSize);
        int y = Mathf.FloorToInt(worldPos.y / chunkSize);
        return new Vector2Int(x, y);
    }

    private void UpdateChunks(Vector2Int centerChunk)
    {
        HashSet<Vector2Int> neededChunks = new HashSet<Vector2Int>();

        for (int x = -loadRadius; x <= loadRadius; x++)
        {
            for (int y = -loadRadius; y <= loadRadius; y++)
            {
                Vector2Int coord = new Vector2Int(centerChunk.x + x, centerChunk.y + y);
                neededChunks.Add(coord);

                if (!loadedChunks.Contains(coord))
                {
                    LoadChunk(coord);
                }
            }
        }

        List<Vector2Int> toUnload = new List<Vector2Int>();
        foreach (Vector2Int coord in loadedChunks)
        {
            if (!neededChunks.Contains(coord))
            {
                toUnload.Add(coord);
            }
        }

        foreach (Vector2Int coord in toUnload)
        {
            UnloadChunk(coord);
        }
    }

    private void LoadChunk(Vector2Int chunkCoord)
    {
        int startX = chunkCoord.x * chunkSize;
        int startY = chunkCoord.y * chunkSize;
        BoundsInt bounds = new BoundsInt(startX, startY, 0, chunkSize, chunkSize, 1);
        int total = chunkSize * chunkSize;

        TileBase[] groundTiles = new TileBase[total];
        TileBase[] shadowTiles = new TileBase[total];
        TileBase[] frontTiles = new TileBase[total];
        TileBase[] topTiles = new TileBase[total];

        for (int y = 0; y < chunkSize; y++)
        {
            for (int x = 0; x < chunkSize; x++)
            {
                int idx = y * chunkSize + x;
                int globalX = startX + x;
                int globalY = startY + y;
                Vector2Int globalPos = new Vector2Int(globalX, globalY);

                groundTiles[idx] = groundTile;

                TileBase currentWall = null;
                if (modifiedWalls.TryGetValue(globalPos, out TileBase savedWall))
                {
                    currentWall = savedWall;
                }
                else if (IsWallAt(globalX, globalY))
                {
                    currentWall = GetDefaultWallTileAt(globalX, globalY);
                }

                topTiles[idx] = currentWall;

                if (currentWall != null)
                {
                    if (!IsWallAt(globalX, globalY - 1))
                    {
                        frontTiles[idx] = GetFrontTileForWall(currentWall);
                    }
                    else
                    {
                        frontTiles[idx] = runtimeInteriorColliderTile;
                    }
                }
                else if (IsWallAt(globalX, globalY + 1))
                {
                    shadowTiles[idx] = runtimeHardShadowTile;
                }
            }
        }

        groundLayer.SetTilesBlock(bounds, groundTiles);
        shadowLayer.SetTilesBlock(bounds, shadowTiles);
        wallFrontLayer.SetTilesBlock(bounds, frontTiles);
        wallTopLayer.SetTilesBlock(bounds, topTiles);

        for (int y = 0; y < chunkSize; y++)
        {
            for (int x = 0; x < chunkSize; x++)
            {
                if (topTiles[y * chunkSize + x] != null)
                {
                    Vector3Int cellPos = new Vector3Int(startX + x, startY + y, 0);
                    wallTopLayer.SetTileFlags(cellPos, TileFlags.None);
                    wallTopLayer.SetColor(cellPos, wallTopTint);
                }
            }
        }

        loadedChunks.Add(chunkCoord);
        RefreshChunkBorderRules(chunkCoord);
    }

    private void UnloadChunk(Vector2Int chunkCoord)
    {
        int startX = chunkCoord.x * chunkSize;
        int startY = chunkCoord.y * chunkSize;
        BoundsInt bounds = new BoundsInt(startX, startY, 0, chunkSize, chunkSize, 1);
        TileBase[] emptyTiles = new TileBase[chunkSize * chunkSize];

        groundLayer.SetTilesBlock(bounds, emptyTiles);
        shadowLayer.SetTilesBlock(bounds, emptyTiles);
        wallFrontLayer.SetTilesBlock(bounds, emptyTiles);
        wallTopLayer.SetTilesBlock(bounds, emptyTiles);

        loadedChunks.Remove(chunkCoord);
    }

    private void RefreshChunkBorderRules(Vector2Int chunkCoord)
    {
        int startX = chunkCoord.x * chunkSize;
        int startY = chunkCoord.y * chunkSize;

        for (int i = -1; i <= chunkSize; i++)
        {
            wallTopLayer.RefreshTile(new Vector3Int(startX + i, startY - 1, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX + i, startY, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX + i, startY + chunkSize - 1, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX + i, startY + chunkSize, 0));

            wallTopLayer.RefreshTile(new Vector3Int(startX - 1, startY + i, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX, startY + i, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX + chunkSize - 1, startY + i, 0));
            wallTopLayer.RefreshTile(new Vector3Int(startX + chunkSize, startY + i, 0));
        }
    }

    private bool IsWallAt(int globalX, int globalY)
    {
        Vector2Int pos = new Vector2Int(globalX, globalY);
        if (modifiedWalls.TryGetValue(pos, out TileBase saved))
            return saved != null;

        if (Mathf.Abs(globalX) <= 2 && Mathf.Abs(globalY) <= 2)
            return false;

        float wallNoise = Mathf.PerlinNoise((globalX + seed) * noiseScale, (globalY + seed) * noiseScale);
        return wallNoise > 0.45f;
    }

    private TileBase GetFrontTileForWall(TileBase topTile)
    {
        if (topTile != null && oreFrontLookup.TryGetValue(topTile, out TileBase customOreFront))
            return customOreFront;

        return (topTile == oreTile && oreTile != null) ? runtimeOreFrontTile : runtimeWallFrontTile;
    }

    private TileBase GetDefaultWallTileAt(int globalX, int globalY)
    {
        if (oreEntries != null && oreEntries.Count > 0)
        {
            float distFromOrigin = Mathf.Sqrt(globalX * globalX + globalY * globalY);

            for (int i = oreEntries.Count - 1; i >= 0; i--)
            {
                OreSpawnEntry entry = oreEntries[i];
                if (entry.oreTopTile == null || distFromOrigin < entry.minDistanceFromOrigin) continue;
                if (entry.maxDistanceFromOrigin > 0f && distFromOrigin > entry.maxDistanceFromOrigin) continue;

                float oreNoise = Mathf.PerlinNoise(
                    (globalX + seed + entry.noiseOffset) * 0.15f,
                    (globalY + seed + entry.noiseOffset) * 0.15f
                );

                if (oreNoise > entry.noiseThreshold)
                {
                    return entry.oreTopTile;
                }
            }
            return wallTile;
        }

        float fallbackNoise = Mathf.PerlinNoise((globalX + seed + 500) * 0.15f, (globalY + seed + 500) * 0.15f);
        return (oreTile != null && fallbackNoise > 0.72f) ? oreTile : wallTile;
    }

    public bool HasMineableTile(Vector2Int globalTilePos)
    {
        if (placedObjects.ContainsKey(globalTilePos))
            return true;

        Vector3Int cellPos = new Vector3Int(globalTilePos.x, globalTilePos.y, 0);
        TileBase tile = wallTopLayer.GetTile(cellPos);
        return tile != null && tileDataLookup.ContainsKey(tile);
    }

    public bool DamageTile(Vector2Int globalTilePos, int damage)
    {
        // 1) 설치물(횃불, 작업대, 상자) 채광 부분
        if (placedObjects.TryGetValue(globalTilePos, out GameObject placedObj) && placedObj != null)
        {
            if (placedObj.TryGetComponent(out PlaceableObject placeable))
            {
                bool broken = placeable.TakeDamage(damage);
                if (broken)
                {
                    placedObjects.Remove(globalTilePos);
                    placeable.OnBroken(this);
                    Destroy(placedObj);
                    if (SFXManager.Instance != null) SFXManager.Instance.PlayStoneBreak();
                }
                else
                {
                    if (SFXManager.Instance != null) SFXManager.Instance.PlayStoneHit();
                }
                return true;
            }
        }

        // 2) 기존 벽/광석 타일 채광 로직 (아래 기존 코드 그대로 유지)
        Vector3Int cellPos = new Vector3Int(globalTilePos.x, globalTilePos.y, 0);
        TileBase currentTile = wallTopLayer.GetTile(cellPos);
        if (currentTile == null || !tileDataLookup.TryGetValue(currentTile, out TileData data))
            return false;

        if (damage < data.requiredMiningPower)
            return false;

        if (!currentTileHealth.TryGetValue(globalTilePos, out int hp))
        {
            hp = data.maxHealth;
        }

        hp -= damage;

        // 2) 벽/광석 타일 hp -= damage; 아래의 if (hp > 0) / else 부분
        if (hp > 0)
        {
            currentTileHealth[globalTilePos] = hp;
            float ratio = (float)hp / data.maxHealth;

            wallTopLayer.SetTileFlags(cellPos, TileFlags.None);
            wallTopLayer.SetColor(cellPos, Color.Lerp(wallTopTint * 0.45f, wallTopTint, ratio));

            wallFrontLayer.SetTileFlags(cellPos, TileFlags.None);
            wallFrontLayer.SetColor(cellPos, Color.Lerp(Color.gray, Color.white, ratio));

            if (SFXManager.Instance != null)
            {
                if (IsOreTile(currentTile)) SFXManager.Instance.PlayOreHit();
                else SFXManager.Instance.PlayStoneHit();
            }
        }
        else
        {
            if (SFXManager.Instance != null)
            {
                if (IsOreTile(currentTile)) SFXManager.Instance.PlayOreBreak();
                else SFXManager.Instance.PlayStoneBreak();
            }

            currentTileHealth.Remove(globalTilePos);
            modifiedWalls[globalTilePos] = null;

            wallTopLayer.SetTileFlags(cellPos, TileFlags.None);
            wallTopLayer.SetColor(cellPos, wallTopTint);
            wallTopLayer.SetTile(cellPos, null);

            wallFrontLayer.SetTileFlags(cellPos, TileFlags.None);
            wallFrontLayer.SetColor(cellPos, Color.white);
            wallFrontLayer.SetTile(cellPos, null);

            if (wallFrontLayer.TryGetComponent(out CompositeCollider2D composite))
            {
                composite.GenerateGeometry();
            }

            SpawnDroppedItem(globalTilePos, data);

            RefreshWallVisualsAt(globalTilePos + Vector2Int.up);
            RefreshWallVisualsAt(globalTilePos);
            RefreshWallVisualsAt(globalTilePos + Vector2Int.down);

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    wallTopLayer.RefreshTile(new Vector3Int(globalTilePos.x + dx, globalTilePos.y + dy, 0));
                }
            }
        }

        return true;
    }

    private bool IsOreTile(TileBase tile)
    {
        if (tile == null) return false;
        if (tile == oreTile) return true;
        return oreFrontLookup.ContainsKey(tile);
    }

    private void RefreshWallVisualsAt(Vector2Int globalPos)
    {
        Vector3Int cellPos = new Vector3Int(globalPos.x, globalPos.y, 0);
        TileBase top = wallTopLayer.GetTile(cellPos);

        if (top != null)
        {
            bool exposedSouth = !IsWallAt(globalPos.x, globalPos.y - 1);
            TileBase front = exposedSouth
                ? GetFrontTileForWall(top)
                : runtimeInteriorColliderTile;
            wallFrontLayer.SetTile(cellPos, front);
            shadowLayer.SetTile(cellPos, null);
        }
        else
        {
            wallFrontLayer.SetTile(cellPos, null);
            bool hasNorthWall = IsWallAt(globalPos.x, globalPos.y + 1);
            shadowLayer.SetTile(cellPos, hasNorthWall ? runtimeHardShadowTile : null);
        }

        if (wallFrontLayer.TryGetComponent(out CompositeCollider2D composite))
        {
            composite.GenerateGeometry();
        }
    }

    private void SpawnDroppedItem(Vector2Int globalTilePos, TileData data)
    {
        if (data == null) return;
        Vector3 spawnPos = new Vector3(globalTilePos.x + 0.5f, globalTilePos.y + 0.5f, 0f);
        SpawnDroppedItem(spawnPos, data.dropItem, data.dropAmount);
    }

    public void SpawnDroppedItem(Vector3 worldPos, ItemData item, int amount)
    {
        if (droppedItemPrefab == null || item == null || amount <= 0) return;

        Vector2 scatter = Random.insideUnitCircle * 0.22f;
        GameObject itemObj = Instantiate(droppedItemPrefab, worldPos + (Vector3)scatter, Quaternion.identity);

        if (itemObj.TryGetComponent(out DroppedItem droppedItem))
        {
            droppedItem.Initialize(item, amount);
        }
    }

    public bool CanPlaceAt(Vector2Int globalTilePos)
    {
        if (wallTopLayer == null) return false;
        Vector3Int cellPos = new Vector3Int(globalTilePos.x, globalTilePos.y, 0);

        // 벽이나 광석이 없는 빈 바닥이고, 이미 다른 설치물이 없어야 설치 가능
        return wallTopLayer.GetTile(cellPos) == null && !placedObjects.ContainsKey(globalTilePos);
    }

    public void RegisterPlacedObject(Vector2Int globalTilePos, GameObject obj)
    {
        placedObjects[globalTilePos] = obj;
    }

    public GameObject GetPlacedObjectAt(Vector2Int globalTilePos)
    {
        placedObjects.TryGetValue(globalTilePos, out GameObject obj);
        return obj;
    }

    public void RemovePlacedObject(Vector2Int globalTilePos)
    {
        placedObjects.Remove(globalTilePos);
    }
}