using UnityEngine;
using UnityEngine.EventSystems;

public class PlayerPlacer : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private ChunkManager chunkManager;
    [SerializeField] private Camera mainCamera;

    [Header("Placement Settings")]
    [SerializeField] private float placeRange = 3.5f;
    [SerializeField] private int previewSortingOrder = 4;

    private SpriteRenderer previewRenderer;

    private void Start()
    {
        if (mainCamera == null) mainCamera = Camera.main;
        if (chunkManager == null) chunkManager = FindFirstObjectByType<ChunkManager>();

        // 타일 스냅 미리보기용 고스트 오브젝트 자동 생성
        GameObject previewObj = new GameObject("PlacementPreview");
        previewRenderer = previewObj.AddComponent<SpriteRenderer>();
        previewRenderer.sortingOrder = previewSortingOrder;
        previewRenderer.enabled = false;
    }

    private void Update()
    {
        if (InventoryManager.Instance == null || chunkManager == null || mainCamera == null)
            return;

        // UI 위를 클릭 중이거나 제작 창이 열려 있으면 설치/회수 무시
        if ((CraftingUI.Instance != null && CraftingUI.Instance.IsOpen) ||
            (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()))
        {
            previewRenderer.enabled = false;
            return;
        }

        Vector3 mouseWorld = mainCamera.ScreenToWorldPoint(Input.mousePosition);
        Vector2Int targetCell = new Vector2Int(Mathf.FloorToInt(mouseWorld.x), Mathf.FloorToInt(mouseWorld.y));
        Vector3 snappedCenter = new Vector3(targetCell.x + 0.5f, targetCell.y + 0.5f, 0f);
        bool inRange = Vector2.Distance(transform.position, snappedCenter) <= placeRange;

        // 1) 우클릭: 사거리 내 설치된 횃불 회수
        if (Input.GetMouseButtonDown(1) && inRange)
        {
            TryPickupPlacedObject(targetCell);
        }

        // 2) 현재 손에 든 아이템이 설치형(placeablePrefab 보유)인지 확인
        ItemData selectedItem = InventoryManager.Instance.GetSelectedItem();
        if (selectedItem == null || selectedItem.placeablePrefab == null)
        {
            previewRenderer.enabled = false;
            return;
        }

        bool canPlace = inRange && chunkManager.CanPlaceAt(targetCell);

        // 반투명 미리보기 표시
        previewRenderer.enabled = true;
        previewRenderer.sprite = selectedItem.icon;
        previewRenderer.transform.position = snappedCenter;
        previewRenderer.color = canPlace
            ? new Color(0.6f, 1f, 0.6f, 0.55f)   // 설치 가능: 연두빛 반투명
            : new Color(1f, 0.4f, 0.4f, 0.45f);  // 설치 불가: 붉은빛 반투명

        // 3) 좌클릭: 바닥에 설치 및 인벤토리 1개 차감
        if (Input.GetMouseButtonDown(0) && canPlace)
        {
            PlaceObject(selectedItem, targetCell, snappedCenter);
        }
    }

    private void PlaceObject(ItemData item, Vector2Int cellPos, Vector3 worldCenter)
    {
        GameObject placed = Instantiate(item.placeablePrefab, worldCenter, Quaternion.identity);
        chunkManager.RegisterPlacedObject(cellPos, placed);

        if (placed.TryGetComponent(out TorchLight torch))
        {
            torch.sourceItem = item;
            torch.gridPos = cellPos;
        }

        InventoryManager.Instance.RemoveItem(item, 1);
    }

    private void TryPickupPlacedObject(Vector2Int cellPos)
    {
        GameObject existing = chunkManager.GetPlacedObjectAt(cellPos);
        if (existing == null) return;

        if (existing.TryGetComponent(out TorchLight torch) && torch.sourceItem != null)
        {
            int leftover = InventoryManager.Instance.AddItem(torch.sourceItem, 1);
            if (leftover > 0) return; // 가방이 꽉 찼으면 회수 취소
        }

        chunkManager.RemovePlacedObject(cellPos);
        Destroy(existing);
    }
}
