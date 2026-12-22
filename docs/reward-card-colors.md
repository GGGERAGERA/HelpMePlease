# Цвета reward-карточек

## Основная игра

Карточка `Assets/_Project/prefabs/UI/_UpdateUI/PF_UpgradeCard.prefab` использует
`compactPreset` для наград конструктора. Для остальных наград в `RewardVisuals/`
заданы три профиля.

- `WeaponCore.asset`: Pistol, LaserSword, ImpulseGun, ArcEmitter, LinkPair,
  CoreUpgrade, LinkMatrix, ModuleDamage — красный.
- `Ring.asset`: RingSpeed, RingPower, AddMount, NewRing, RingCapacity — синий.
- `Subject.asset`: MaxHealth, MoveSpeed — зелёный; fallback для legacy UpgradeData.

Mapping хранится в поле `rewardKinds` каждого preset. Список presets и fallback
назначены на `RewardCardButton` базового prefab. CORE не объединён с WEAPON в данных.
Новый visual type: создать `UI > Reward Card Visual Preset`, назначить rewardKinds,
настроить States и добавить asset в Visual Presets базового prefab.

В Inspector доступны Normal / Highlighted / Pressed / Selected / Disabled,
множитель и длительность перехода, ссылки Target Graphic (рамка) и Header Accent.
Статичные спрайты Chassis, Ticket, Rim и Socket лежат в `Assets/_Project/art/UI/Workshop42/`.
За наполнение отвечает `UpgradeCardView`, за оформление основной карточки — `RewardCardButton`.

## Workshop42Surface

В `Assets/_Project/Dev/Labs/Workshop42Full/Rewards/` окно `PF_RewardChoices` содержит
три экземпляра `PF_RewardCard`. Цвет обводки задаёт обычный Button. При повышении
ранга отдельная строка показывает изменение уровня, под названием указано место детали.
Вариант `PF_LootReel` содержит девять ячеек `PF_LootTile` для прокрутки сундука.
Сценарий `Workshop42BunkerTests.RewardChoicesAndSectorExit` проходит оба окна.

## Проверки основной карточки

Повторная проверка: `Tools > Subject42 > Verify Reward Colors`.
Тест `FourRewardTypesAndStates` размещает четыре экземпляра общего prefab вместе
только для QA: WEAPON, CORE, RING, SUBJECT. В игровом flow по-прежнему три карточки.
Кадры: `Artifacts/GeneratedQA/RewardStyle/types-*.png`.
Результаты тестов: `Artifacts/GeneratedQA/RewardColors/results.xml`.

Проверено в Unity 6000.3.13f1, 1920×1080: обе визуальные проверки, level-up,
normal anomaly и special anomaly — PASS (5 из 6 проверок общего прогона).
Существующий `WorldLootChestReelGrantsExactlyTheStoppedReward` дважды остановился
на строке 48 до открытия UI: ожидался Opening, получен Closed. Gameplay-код
сундука не менялся; успешный полный прогон не заявляется.
Полный результат этих шести проверок сохранён в `RewardColors/regression-results.xml`.
