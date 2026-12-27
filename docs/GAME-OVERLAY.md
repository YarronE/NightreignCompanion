# Game overlay and expedition controls

## Enter play

1. Use normal borderless or windowed desktop presentation. Launch `Start-Companion.cmd` for the expedition surface. After tray or edit-shortcut recovery is available, the app tries once to find exactly one recognized Nightreign window. If the game is absent, the play panel remains open. Use **连接游戏** after starting the game. With ambiguous targets, use **识别与校准**, explicitly select the desired window and OCR language, then **进入游戏叠加**.
2. Open equipment and inspect the starter in its first cell. Open the full map at its default zoom with the blue player marker and multiple recognizable landmarks in view. Return focus to the game to see the overlay.
3. **Ctrl+Alt+N** toggles the overlay. **Ctrl+Alt+E** or tray recovery opens the panel. The play launcher honors the shortcut preferences saved in the offline workspace. **回到游戏** resumes play. Changing application focus, minimizing, closing or losing the selected client suppresses the overlay. Only explicit entry may request game focus once.
4. Opening the executable without arguments, or `scripts/Start.ps1`, still runs the full offline workspace. Its explicit **叠加到游戏** action may transfer manual context. The play launcher starts independently. A confirmed three-point manual route takes priority until cleared.

The title and an empty transition should be quiet. A recognized Roundtable view shows the selected party plan, role, target and branch. This reflects the assistant's choices only. Choose the actual expedition size in the game. With the play panel focused, **Ctrl+B** opens the build desk and **Ctrl+Enter** returns to play. The normal global edit and visibility keys can be remapped separately. The field-test entry with `--game-overlay` uses this same play surface.

## Ironeye coaching

Open [the three-part walkthrough](../Practice-Ironeye.cmd) before launching the game, or choose **试走三段** from the panel. It uses original schematic locations. After meeting a friend, try **自己再走两张图**. The order can be reversed. Choose the first action twice before comparing the two sets of reasons, or request help at any time. Closing practice discards the examples.

For an ordinary expedition, select Ironeye in the game. Open the panel and choose **开启铁眼带练**. If another role or opening is already selected, choose Ironeye deliberately. With an empty, automatic setup the button starts an Ironeye plan without saving a different character. No relic checklist is required. **关闭带练** restores normal planning. A hand-calibrated route takes precedence.

| In the panel | What changes |
| --- | --- |
| **直接带路** | Opening the registered map starts one spending suggestion. **为什么**, **没找到** and **到了怎么做** unpack the current reason, landmark or action. **查看整条计划** expands the planner when available. After **没找到**, exclude an unsafe leg with **这条路走不了，换一站**. |
| **只给线索** or **自己试** | A question or neutral facts replace the suggested stop. The map, stop list and field pointer withhold the answer. Pick first, then use **对照我的选择**, or request **这次直接告诉我** for this decision. |
| **你看错了** | Retire the disputed estimate and direction. **恢复估算** explicitly retries it. For a key, choose **我没拿到钥匙** and use **撤销更正，我有钥匙** to undo. |
| **朋友带路** | Look at the friend's in-game marker. **约在普通教堂** needs one unambiguous eligible church. Alternatively right-click a visible in-circle location in the panel. A labeled blue flag replaces the route. Clicking empty space makes an unnamed meeting. **队伍走了** clears it. **我跟丢了** offers a phrase to ask for another marker. |
| **我来提议下一站** | Propose one leg from your own balance. Ask for a clue or a comparison if needed. Use **交还朋友** to cancel. Arrival or a new meeting hands control back. The companion never sends a message or reads a team marker. |
| **先不讲** | Pause ordinary coaching. Recovery and return still take precedence. Use the normal overlay toggle to hide everything. |

At a camp or ruins with a shortfall, check for an isolated enemy before committing. A later affordable balance can replace that local task with a grace. The field can keep a short-lived bearing or site task. New teaching waits for the map. Following a friend does not set party size. A return deadline or immediate danger interrupts help. Recheck position after a level loss. After accepted results or a verified hub return, at most one observed level change appears in the panel. Dismiss it with **收起回顾**. It does not establish how the player leveled or whether they learned.

**记住铁眼的升级提醒** stores only the chosen level of help for this topic in `local/settings/coach.json`. Uncheck it to remove the saved value while keeping the current choice for this outing. **恢复默认** clears it and restores direct guidance. Practice and replay cannot write the live preference.

## Plan a run

- **遗物与流派** opens [the community guide](COMMUNITY-BUILDS.md). Set party size, compare eight builds for the selected character, inspect route guides and videos, or enter relics in **我的收藏**. The standalone [Plan-Build.cmd](../Plan-Build.cmd) can also start a plan before the game is open. Confirm only actual equipped ordinary relics. The temporary **按槽位核对遗物** list shows the planned vessel and each exact roll. Inspect the real vessel and items in Relic Rites. **收藏匹配** counts matching collection entries. After equipping the displayed set in the game, use **我已在游戏里装备这组遗物** to confirm it. The starter property button appears when a single matching physical inventory slot is known. Check its panel before confirming. The opening is a preference. Locking it is optional. The equipment and route guidance follow qualifying pickups. Returning to the hub clears the equipped set and suggests a fresh opening from the collection.

- **角色** defaults to the stored preference while waiting for a known starting weapon in the first physical slot. Pick a role to override it. **夜王** supports a local portrait, explicit matchup, or **夜王未知，通用发育**. Results or a new connection clear run-specific choices.
- **开局倾向** lists alternatives based on the current role and equipment. Pick a preference or use **自动推荐**. Check **锁定开局倾向，不随掉落转型** only to keep the same tactic throughout the outing. The panel identifies key weapons, a proposed main and complementary use when possible, temporary supplies, and level gaps. Adjust the milestone and optional return timer under **识别与校准**. During its final 30 seconds the planner keeps only a required circle entry.
- Under **本局装备**, expand **核对战技和法术** when offered. Read the actual item panel before checking a skill or spell. A name alone cannot confirm its rolled ability. Uncheck a mistake or remove the entry when the item is lost. The assistant can change the task at a stop even when the order of stops stays the same.
- Gold marks the current leg. Blue dashes show later stops. Intermediate opportunities include a rune source before a grace, a weapon or counter search, flask capacity, and a mine before a possible smithing stop. No route can prove a specific item will drop. Two close positions can advance the route. Only an explicit confirmation or observed inventory or HUD change supplies an actual reward.
- Right-click the current registered map in the play panel to select an end. A nearby detected icon takes precedence over a free point. **自动选终点** restores open planning. **完成本站** and **避开本站** remove a known location. The latter also prevents a forced recovery visit. A known smaller safe circle can cancel a destination.
- With **手标圈线**, left-click the center and then the rim. The gold dashed outline applies to the complete plan. A fresh detected safe circle bounds this selection. If a new ring cuts it off, the detected ring takes over. **恢复自动圈** removes the manual limit. An unmatched view cannot erase known exclusions. Reopen at default zoom if a position or registration expires.
- Start with an overview showing the player and nearby landmarks. A registered pan or zoom keeps the itinerary. **路线预览** means the player is off screen. **在图外** identifies an off-screen destination. Edge numbers and the **图外** suffix also preserve intermediate stops when a zoom shows the first and third locations but hides the second. A gray site marked **圈外** is informational. The dashed white or blue outline labeled **上次白圈** or **上次蓝圈** is a recent observation. After six seconds with no acceptable boundary all boundary-dependent routes stop. Recenter or zoom out to relocate.
- For 30 seconds from a nearby Great Church or Fort fix, **Ctrl+Alt+E** can record an empty chest or a key from the field HUD. The last site is named. After the direction expires only the search action and a conditional fallback remain under the compass. A correction acknowledges the key and checks readiness without making a new position claim. Level loss, recovery, a return or a different capture suppresses the task.
- The wheel over the assistant map zooms the preview around the pointer. Middle-drag to pan or double middle-click to reset. Picking in the magnified map uses inverse projection. The assistant never zooms the game itself.
- Lines represent order. Cliffs, floors, enemies and travel times remain unknown. Closing the map removes lines. A compass marker shows the angle between the last mapped bearing and the current camera heading. The marker expires within 20 seconds, after six seconds without an updated automatic boundary or on loss of position. Without readable compass letters only the geographic direction remains. The HUD can still report a new key, a confirmed level gain, more flask charges or a need to recover. Disable **按常规费用估算升级** for an unusual ruleset. **卢恩够升级** and manual levels override an estimated price.

After a map has identified the player, multiple consistent Roundtable observations can also close an outing when the results page is missed. This requires three distinct accepted observations over at least 650 ms, with no intervening different scene, source change or gap over two seconds. Once cleared, the next Roundtable plan is retained. An unknown screen, a loading screen and a system notice do not imply an outcome.

## Resolve the current stop

At a Great Church or Fort the current action follows the nearby site even after the next leg has been drawn. In the panel, **没找到，去下一站** skips that search without crediting a clear. A subsequent **拿到钥匙** corrects the outcome. A planned Evergaol appears only when ready. Gray markers indicate alternatives or later opportunities. **钥匙已用** retires the key at the prison. A separate consumable correction is available in the run inventory.

## Inspect equipment

Inspect a weapon until the name and cursor stabilize. Confirm a missed key or supply in **本局装备** during the current run. The four consumable cells require a clear independent highlight and two repeated exact captions. An automatic supply expires after 60 seconds and can be removed earlier. Explicitly confirmed supplies stay until removed or the run ends. Opening a ground, orb or shop selection never credits a purchase or pickup.

Use **识别与校准** for manual hand assignment, the six-weapon list, ground or shop context, prices, actual replacement, relics and orb details. For missing landmarks, use **识别设置** then **补充地点和夜王图标** on a default-zoom map. Templates are stored only in local settings. See the [setup guide](BUILD-GUIDE.md) for preparation, sources and private replay commands.

## Rehearsal and timing

**地图推演** and [Plan-Route.cmd](../Plan-Route.cmd) read a selected screenshot or recent local replay. Expand the party and supplies row to simulate party size, flask count and rune balance. The low-level key pickup example offers three side-by-side states. Each preserves the current build. Changing the simulated level clears the old balance. A blank balance is unknown. The practice session never changes live settings, inventory or marks.

[Practice-Dodge.cmd](../Practice-Dodge.cmd) and **闪避练习** separate six ordinary Gladius tells from a 30/60 fps timing exercise. The exercise stops on focus loss. **关图后显示普通三头野兽躲法** pins a static note to the field HUD for that matchup only. It yields to map, equipment, critical recovery and return guidance. A change of opponent or end of run removes the pin. No game move currently has an approved live timing cue. See [validation](VALIDATION.md).

## Orb weapon review

On a recognised dormant-power heading, a stable single weapon detail panel can contribute a candidate. List-only pictures and multiple attack columns cannot identify the selected weapon automatically. A configured selected-name crop is also supported. A genuine orb capture is still needed to validate the layout in the player's game.

After Ctrl+Alt+E, open **识别与校准** and expand **光球 · 比较候选与确认领取**. Start a new review for a different orb. If the screen was unreadable, enter the exact weapon name and visible effect captions for each choice. Select a reviewed candidate to see role/preference and confirmed-hand guidance. After acquiring the item in the game, select that candidate and confirm the acquisition; check confirmed fire coverage only if actually verified. Cancel to keep the existing inventory. A full known bag requires reconciling the item actually discarded first. The same panel can record a manually reviewed passive instead. A single review allows one acquisition.
