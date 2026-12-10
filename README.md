# Project ALICE — Unity 6 Training Arena

Scripts:

- `Assets/Scripts/Editor/AliceMapGenerator.cs` — menyu: **Project ALICE → Generate Training Arena**
- `Assets/Scripts/AI/AliceNpcBrain.cs` — NPC aqli (perception → HTTP POST → action)
- `Assets/Scripts/AI/AliceModels.cs` — JSON modellari

## Ishga tushirish

1. Skriptlarni Unity 6 (URP) loyihasining `Assets/Scripts/` papkasiga qo'ying, kompilyatsiya tugashini kuting.
2. Yangi sahna oching (`File → New Scene`), so'ng **Project ALICE → Generate Training Arena** ni bosing.
3. Sahnani saqlang (`Ctrl+S`).
4. Har bir `Alice_NPC_0X` obyektida `AliceNpcBrain.serverUrl` ni noutbukdagi ALICE server manziliga o'zgartiring
   (masalan `http://192.168.1.100:8000/decide`).
5. **Play** ni bosing. Server o'chiq bo'lsa NPC'lar lokal rejimda tasodifiy yurishadi (Console'da bitta ogohlantirish).

Generator `Assets/ALICE_Generated/` ichiga materiallar va NavMesh (`AliceArenaNavMesh_<SceneName>.asset`) ni saqlaydi
va `Resource` tegini avtomatik qo'shadi. ALICE server LAN'da oddiy `http://` orqali ishlagani uchun `Player Settings → Other → Allow downloads over HTTP` ni ham `Always allowed` ga o'rnatadi. Qayta bosilsa eski map o'chirilib yangisi quriladi.

## Test server

Haqiqiy ALICE tayyor bo'lmasa, `Server/alice_server.py` bilan sinab ko'ring (faqat Python standart kutubxonasi, Python 3.8+):

```bash
python Server/alice_server.py --host 0.0.0.0 --port 8000
```

`serverUrl` = `http://<noutbuk-LAN-IP>:8000/decide`. Windows Firewall 8000-portga ruxsat so'rasa, **Private network** uchun ruxsat bering.
Rollar: `Collector` resurslarni yig'adi, `Scout` patrul/razvedka qiladi, `Guard` qo'riqlash nuqtalari orasida yuradi va yaqin NPC'ni ko'rsa to'xtaydi.

## Server kontrakti

NPC har `decisionInterval` soniyada `POST serverUrl` (`Content-Type: application/json`) yuboradi:

```json
{
  "npc_id": "npc_01",
  "role": "Scout",
  "position": {"x": -15.0, "y": 0.0, "z": -15.0},
  "forward": {"x": 0.7, "y": 0.0, "z": 0.7},
  "has_nearest_resource": true,
  "nearest_resource_name": "EnergyCore_01",
  "nearest_resource_position": {"x": -16.0, "y": 0.5, "z": -3.0},
  "nearest_resource_distance": 12.04,
  "available_resource_count": 4,
  "other_npcs": [{"npc_id": "npc_02", "role": "Collector", "position": {"x": 16.0, "y": 0.0, "z": -6.0}, "distance": 32.2}],
  "last_action": "move_to",
  "last_action_result": "success",
  "score": 0,
  "game_time": 12.5
}
```

`last_action_result`: `none`, `in_progress`, `success`, `blocked` (devorga urildi / yo'l yo'q),
`invalid_target`, `collected`, `no_resource_in_range`, `unknown_action`.

Server javobi:

```json
{"action": "move_to", "target": {"x": 5.0, "y": 0.0, "z": 5.0}, "thought": "Checking the east street", "say": "On my way"}
```

`action`: `move_to` (target kerak), `collect` (eng yaqin resursga borib oladi, +10 ball), `patrol`, `idle`.
