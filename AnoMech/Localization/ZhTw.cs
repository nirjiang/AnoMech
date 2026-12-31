using System;

namespace AnoMech.Localization;

internal static class ZhTw
{
    private static string? Lookup(string source) => source switch
    {
        "No scenario selected." => "尚未選擇練習項目。",
        "In a multiplayer session -- only the host's Start button runs it." => "多人連線中，僅主持人可按「開始」進行練習。",
        "No strat available for this region yet." => "此地區尚無可用打法。",
        "cancelled" => "已取消",
        "the run this start was for has moved on" => "這次啟動所對應的練習已變更",
        "not in a zone" => "尚未進入區域",
        "no local player" => "找不到本機玩家",
        "the zone was not entered (see the log)" => "未進入區域（請查看記錄）",
        "nothing to restart" => "沒有可重新開始的練習",
        "Fell off the arena" => "掉出場地",
        "Futures Rewritten" => "絕伊甸",
        "The Omega Protocol" => "絕歐米茄",
        "The Unending Coil of Bahamut" => "絕巴哈姆特",
        "The Weapon's Refrain" => "絕神兵",
        "Dancing Mad" => "妖星亂舞（原版）",
        "P1 Fatebreaker" => "P1 絕命戰士",
        "P2 Usurper of Frost" => "P2 希瓦・米特隆",
        "P3 Oracle of Darkness" => "P3 暗之巫女",
        "P4 Usurper & Oracle" => "P4 希瓦與暗之巫女",
        "P5 Pandora" => "P5 潘朵拉",
        "Multi-phase" => "跨階段連戰",
        "Full phase" => "完整階段",
        "P1 to P2" => "P1 到 P2",
        "P1 to P3" => "P1 到 P3",

        "Fight Fatebreaker from the pull and deplete his HP before enrage (JP only, experimental)." => "從開打練到時間切前擊倒絕命戰士（僅限 JP，實驗中）。",
        "Start with the boss's Cyclonic Break and handle Powder Mark with boss HP but no DPS check (JP only)." => "從本體的 Cyclonic Break 開始，處理 Powder Mark，含王的血量，無 DPS 檢查（僅限 JP）。",
        "Start at Powder Mark and practice Utopian Sky through the image's Cyclonic Break with boss HP but no DPS check (JP only)." => "從 Powder Mark 開始練習 Utopian Sky，直到分身施放 Cyclonic Break，含王的血量，無 DPS 檢查（僅限 JP）。",
        "Start with Fatebreaker away and practice Turn of the Heavens through his return with boss HP but no DPS check (JP only)." => "從絕命戰士離場開始練習 Turn of the Heavens，直到本體回場，含王的血量，無 DPS 檢查（僅限 JP）。",
        "Start at Burnished Glory and handle the four Fall of Faith tethers through the next Burnished Glory with boss HP but no DPS check (JP only)." => "從 Burnished Glory 開始，處理四條 Fall of Faith 連線，直到下次 Burnished Glory，含王的血量，無 DPS 檢查（僅限 JP）。",
        "Start at the last Powder Mark and handle Burnt Strike and the Explosion towers with boss HP but no DPS check (JP only)." => "從最後一次 Powder Mark 開始，處理 Burnt Strike 和 Explosion 踩塔，含王的血量，無 DPS 檢查（僅限 JP）。",
        "Start at Quadruple Slap, reach 20% HP or less by Absolute Zero, then destroy the crystals and Ice Veil (JP only, experimental)." => "從 Quadruple Slap 開始，在 Absolute Zero 前壓至 20% HP 以下，再擊破水晶與 Ice Veil（僅限 JP，實驗中）。",
        "Practice Diamond Dust from the Usurper's opening dash without boss HP or a DPS check." => "從希瓦・米特隆開場衝刺開始練習 Diamond Dust，無王的血量或 DPS 檢查。",
        "Practice Light Rampant from the Usurper's transformation without boss HP or a DPS check." => "從希瓦・米特隆變身開始練習 Light Rampant，無王的血量或 DPS 檢查。",
        "Practice the Crystals of Light and Dark positions from Absolute Zero to Endless Ice Age without boss HP or a DPS check (JP only)." => "從 Absolute Zero 到 Endless Ice Age，練習 Crystals of Light and Dark 站位，無王的血量或 DPS 檢查（僅限 JP）。",
        "Start at intermission and destroy four Crystals of Light and the Ice Veil before Endless Ice Age, skipping the boss HP check (JP only)." => "跳過王的血量檢查，從轉場開始，在 Endless Ice Age 前擊破四顆 Crystals of Light 與 Ice Veil（僅限 JP）。",
        "Start at Hell's Judgment and push the Oracle below 20% HP by Memory's End (JP only, experimental)." => "從 Hell's Judgment 開始，在 Memory's End 前將暗之巫女的 HP 壓到低於 20%（僅限 JP，實驗中）。",
        "Practice Ultimate Relativity from the opening time stop without boss HP or a DPS check." => "從開場時間停止開始練習 Ultimate Relativity，無王的血量或 DPS 檢查。",
        "Practice Apocalypse from Spell-in-Waiting Refrain without boss HP or a DPS check." => "從 Spell-in-Waiting Refrain 開始練習 Apocalypse，無王的血量或 DPS 檢查。",
        "Start at Materialization, balance both bosses' HP and bring them down before enrage while protecting the Fragment (JP only, experimental)." => "從 Materialization 開始，保護 Fragment、平衡雙王血量並在時間切前擊倒雙王（僅限 JP，實驗中）。",
        "Practice Darklit Dragonsong from the Usurper's dragon transformation without boss HP or a DPS check." => "從希瓦・米特隆化龍開始練習 Darklit Dragonsong，無王的血量或 DPS 檢查。",
        "Practice Crystallize Time from the floor freeze without boss HP or a DPS check." => "從地面結冰開始練習 Crystallize Time，無王的血量或 DPS 檢查。",
        "Start at Fulgent Blade, survive Pandora's Box and deplete Pandora's HP during Paradise Lost (JP only, experimental)." => "從 Fulgent Blade 開始，撐過 Pandora's Box，在 Paradise Lost 期間擊倒潘朵拉（僅限 JP，實驗中）。",
        "Practice Fulgent Blade from the opening cast without boss HP or a DPS check." => "從開場詠唱開始練習 Fulgent Blade，無王的血量或 DPS 檢查。",
        "Practice the tower sequence from the Paradise Regained cast without boss HP or a DPS check." => "從 Paradise Regained 開始詠唱時練習連續踩塔，無王的血量或 DPS 檢查。",
        "Start at Fatebreaker and meet both phases' HP checks through the Ice Veil (JP only, experimental)." => "從絕命戰士開始，通過兩階段血量檢查，直到 Ice Veil（僅限 JP，實驗中）。",
        "Start at Fatebreaker and meet all three phases' HP checks through Memory's End (JP only, experimental)." => "從絕命戰士開始，通過三階段血量檢查，直到 Memory's End（僅限 JP，實驗中）。",
        "Inner Circle" => "內圈",
        "Ring" => "環形",
        "DZ Zenith Waymarks" => "DZ Zenith 場標",
        "Aether Markers" => "Aether 場標",
        "Diamond Waymarks" => "菱形場標",
        "[LPDU] Big Box" => "[LPDU] 大方框",
        "Standard" => "標準",
        "JP · Lily Doll (1 NE / 2 SE / 3 SW / 4 NW)" => "JP · Lily Doll（1 東北 / 2 東南 / 3 西南 / 4 西北）",
        "Fatebreaker did not spawn" => "絕命戰士未出現",
        "Enrage reached with the party alive" => "全隊仍存活時進入時間切",
        "The Usurper did not spawn" => "希瓦・米特隆未出現",
        "The intermission's crystals did not all spawn" => "轉場水晶未全數出現",
        "Endless Ice Age went off with the Ice Veil standing" => "Endless Ice Age 結算時尚未擊破 Ice Veil",
        "The Oracle did not spawn" => "暗之巫女未出現",
        "The Usurper and the Oracle did not both spawn" => "希瓦與暗之巫女未全數出現",
        "Pandora did not spawn" => "潘朵拉未出現",
        "Paradise Lost went off with Pandora standing" => "Paradise Lost 結算時仍未擊倒潘朵拉",
        "Pandora's Box landed without a tank limit break covering the party" => "Pandora's Box 命中時，坦克 LB 未覆蓋全隊",
        "Titan wasn't awakened" => "Titan 未覺醒",
        "Every Thermal Low was cleansed" => "所有 Thermal Low 都已解除",
        "Mitigate the solo orbs before taking the second orb" => "單吃第一顆球時請先開減傷，再接第二顆",
        "Stack on the far cardinal with ST party mitigation for the cross" => "十字攻擊時在遠端正方位集合，ST 開團體減傷",
        "ST must take Mesohigh" => "ST 必須接 Mesohigh",
        "First eruption needs MT LB3, tanks SE/NW and the party at 1" => "第一次 Eruption 時 MT 開 LB3，雙坦分站東南與西北，其他人在 1 號場標集合",
        "Hold formation with ST party mitigation for Mistral Song" => "Mistral Song 時維持隊形，ST 開團體減傷",
        "Refresh MT LB3 with about two seconds left" => "剩約兩秒時 MT 再開 LB3",
        "MT needs all three bars for Suppression" => "Suppression 階段 MT 需要三格 LB",
        "impossible scenario settings" => "場景設定無法同時成立",
        "a strat needs a full party" => "此打法需要滿隊",
        "wiped: you died, restarting" => "滅團：你已陣亡，正在重新開始",
        "wiped: the whole party is down, restarting" => "滅團：全員陣亡，正在重新開始",
        "cleared" => "通關",
        "cleared with mistakes" => "通關但有失誤",
        "Center" => "中央",
        "N" => "北",
        "NE" => "東北",
        "E" => "東",
        "SE" => "東南",
        "S" => "南",
        "SW" => "西南",
        "W" => "西",
        "NW" => "西北",
        "Offline" => "離線",
        "InZone" => "已進入區域",
        "Running" => "進行中",
        "RunningWithMistake" => "進行中（有失誤）",
        "Failed" => "失敗",
        "Frozen" => "已凍結",
        "CompletedWithMistake" => "完成但有失誤",
        "CompletedFailed" => "已結束（失敗）",
        "Succeeded" => "成功",
        "Sprint (or another speed buff)" => "衝刺或其他加速狀態",
        "the previous run" => "上一次練習",
        "not logged in" => "尚未登入",
        "not in an inn" => "不在旅館房間內",
        "zoning" => "正在切換區域",
        "the zone" => "區域載入",
        "busy (cutscene, NPC event, crafting, trading, zoning, combat, mounted, queued, etc.)" => "角色忙碌中（過場動畫、NPC 事件、製作、交易、切換區域、戰鬥、騎乘、排隊等）",
        "seated, dozing or in an emote" => "正在坐下、打盹或使用情感動作",
        "a fashion accessory is out" => "正在使用時尚配件",
        "Reaper's Threshold is up (the Hell's Ingress/Egress portal); start once it has ended" => "Reaper 的 Threshold（Hell's Ingress/Egress 傳送門）仍在，請等效果結束後再開始",
        "the debug send hold" => "除錯傳送限制",
        "the last action" => "上一個動作",
        "there is no local player to check the position against" => "找不到本機玩家，無法確認位置",
        "the send filter did not arm" => "傳送篩選器未啟用",
        "the receive filter did not arm" => "接收篩選器未啟用",
        "no heartbeat opcode" => "找不到心跳封包操作碼",
        "a zone transition is in progress" => "正在切換區域",
        "logging out" => "正在登出",
        "The embedded server isn't implemented yet." => "內建伺服器尚未實作。",
        "not ready" => "尚未準備好",
        "scenario setup mismatch" => "場景設定不符",
        "You were banned from the session by the host." => "主持人已將你封鎖。",
        "You were removed from the session by the host." => "主持人已將你移出房間。",
        "the host chose a scenario this build doesn't have" => "目前版本沒有主持人選擇的練習項目",
        "Lost the host's messages after a connection drop." => "斷線後遺失主持人的訊息。",
        "no response" => "無回應",
        "Check the code, or ask the host whether their session is still up." => "請確認代碼，或詢問主持人是否仍開著房間。",
        "Lost contact with the host." => "與主持人失去連線。",
        "Check the address, and that the server is running and reachable." => "請確認位址、伺服器是否運作及網路連線。",
        "the selected duty requires a supported combat job" => "所選副本需要使用支援的戰鬥職業",
        "queued as a tank role but not on a tank job" => "選擇了坦克位置，目前職業卻不是坦克",
        "The selected scenario, strategy, or waymarks are unavailable." => "所選練習項目、打法或場標無法使用。",
        "disconnected" => "已斷線",
        "the scenario, settings, or party roster differ from the host" => "練習項目、設定或隊員名單與主持人不同",
        "The scenario settings or party roster changed during the start check. Start again." => "開始前確認期間，場景設定或隊員名單有變動，請重新開始。",
        "A relay password is set, but this connection isn't encrypted (wss://) -- refusing to send it in plaintext." => "已設定中繼伺服器密碼，但連線未使用 wss:// 加密，拒絕以明文傳送。",
        "the relay closed the connection" => "中繼伺服器已關閉連線",
        "the session is on another server" => "房間位於其他伺服器",
        "The relay sent an invalid greeting." => "中繼伺服器送出的交握訊息無效。",
        "This relay doesn't match your AnoMech version -- update the relay." => "中繼伺服器與你的 AnoMech 版本不相容，請更新中繼伺服器。",
        "P4 Crystallize Time (JP): fixed assignment, no markers. Red pairs split by priority H1 > MT > ST > D1 > D2 > D3 > D4 > H2, the earlier one west." => "P4 Crystallize Time（JP）：固定分工，不用標記。紅色兩人依 H1 > MT > ST > D1 > D2 > D3 > D4 > H2 分邊，順位較前者往西。",
        "JP labels vs the party panel: ST = OT, D1 = M1, D2 = M2, D3 = R1, D4 = R2." => "日服標示與隊伍面板的對照：ST = OT，D1 = M1，D2 = M2，D3 = R1，D4 = R2。",
        "Each blue cleanses in the head puddle of the red player the strat routes it to; the four pairs are announced as the debuffs go out. Step in yourself." => "藍色玩家須踏入配對紅色玩家的龍頭水窪解除狀態。分配負面狀態時會公布四組配對，請自行踩入。",
        "The Fragment of Fate was not standing as the bosses fell" => "雙王倒下時 Fragment of Fate 已被擊破",

        "AllaganFieldBlack" => "Allagan Field（黑）",
        "AllaganFieldWhite" => "Allagan Field（白）",
        "Any" => "皆可",
        "BeyondDeathBlack" => "Beyond Death（黑）",
        "BeyondDeathWhite" => "Beyond Death（白）",
        "BombThenLightning" => "Acceleration Bomb → Forked Lightning",
        "BombThenWater" => "Acceleration Bomb → Compressed Water",
        "Circle" => "圓形",
        "Clockwise" => "順時針",
        "CloseAny" => "近線（皆可）",
        "CloseInner" => "近線（內側）",
        "CloseOuter" => "近線（外側）",
        "CounterClockwise" => "逆時針",
        "Cross" => "叉形",
        "Down" => "下",
        "Earth" => "土",
        "Fake" => "假",
        "Far" => "遠",
        "FarAny" => "遠線（皆可）",
        "FarInner" => "遠線（內側）",
        "FarOuter" => "遠線（外側）",
        "FireIceLightning" => "火冰雷",
        "FireLightningIce" => "火雷冰",
        "First" => "第一",
        "FirstAndThirdHowl" => "第一次與第三次 Howl",
        "Forward" => "正向",
        "Free" => "無狀態",
        "Ice" => "冰",
        "IceFireLightning" => "冰火雷",
        "IceLightningFire" => "冰雷火",
        "Left" => "左",
        "Legs" => "腿刀",
        "LightPillar" => "光柱",
        "Lightning" => "雷",
        "LightningFireIce" => "雷火冰",
        "LightningIceFire" => "雷冰火",
        "LightningThenBomb" => "Forked Lightning → Acceleration Bomb",
        "LightningThenShriek" => "Forked Lightning → Cursed Shriek",
        "Line14_25_36" => "14 → 25 → 36",
        "Line14_36_25" => "14 → 36 → 25",
        "Line25_14_36" => "25 → 14 → 36",
        "Line25_36_14" => "25 → 36 → 14",
        "Line36_14_25" => "36 → 14 → 25",
        "Line36_25_14" => "36 → 25 → 14",
        "Mid" => "中距離",
        "MistralSong" => "Mistral Song",
        "MtInvulnsBoth" => "MT 兩次都開無敵",
        "Near" => "近",
        "No" => "否",
        "None" => "無",
        "North" => "北",
        "OppositeTo1" => "與 1 相反",
        "OtInvulnsBoth" => "ST 兩次都開無敵",
        "Real" => "真",
        "Reversed" => "反向",
        "Right" => "右",
        "Second" => "第二",
        "SecondHowl" => "第二次 Howl",
        "ShareMtFirst" => "分傷，MT 先",
        "ShareOtFirst" => "分傷，ST 先",
        "Shield" => "盾",
        "ShriekThenLightning" => "Cursed Shriek → Forked Lightning",
        "ShriekThenWater" => "Cursed Shriek → Compressed Water",
        "South" => "南",
        "SouthEast" => "東南",
        "SouthWest" => "西南",
        "Square" => "方形",
        "Staff" => "杖",
        "Sword" => "劍",
        "Triangle" => "三角形",
        "Up" => "上",
        "WaterThenBomb" => "Compressed Water → Acceleration Bomb",
        "WaterThenShriek" => "Compressed Water → Cursed Shriek",
        "Yes" => "是",
        "Akh morn left pick" => "Akh Morn 左側人選",
        "Akh morn right pick" => "Akh Morn 右側人選",
        "Anchor role" => "基準職責",
        "Antilight0 white" => "Antilight 第一次為白色",
        "Attack F" => "F 攻擊",
        "Attack M" => "M 攻擊",
        "Attack dir" => "攻擊方向",
        "Axe" => "Axe Kick",
        "Bait role" => "誘導職責",
        "Bettle spawn direction" => "甲蟲出現方向",
        "Beyond defence" => "Beyond Defence",
        "Blaster clockwise" => "Blaster 順時針",
        "Blaster start spot" => "Blaster 起點",
        "Blasting images" => "爆炸分身",
        "Boss max hp" => "王的血量上限",
        "Boss spot" => "王的位置",
        "Bound targets" => "Bound of Faith 對象",
        "Cardinal dark inward" => "正方位暗朝內",
        "Center dodge" => "中央閃避",
        "Center points right" => "中央指向右側",
        "Chained healer" => "連鎖補師",
        "Chained tank" => "連鎖坦克",
        "Chaos cast1 real" => "Chaos 第一次為真",
        "Chaos cast2 real" => "Chaos 第二次為真",
        "Chirada song bearing" => "Chirada Mistral Song 方位",
        "Clockwise mask" => "順時針遮罩",
        "Close far tether" => "遠近連線",
        "Confetti stack dps" => "Confetti 分傷 DPS",
        "Confetti stack support" => "Confetti 分傷坦補",
        "Corner" => "角落",
        "Crystal break speed" => "水晶擊破速度",
        "Dark first" => "暗先",
        "Debuff" => "負面狀態",
        "Debuffs" => "負面狀態",
        "Different cycle roles" => "不同循環的職責",
        "Different polarity" => "不同極性",
        "Direction" => "方向",
        "Double order" => "雙重順序",
        "Dps gets confused" => "DPS 帶有 Confused",
        "Dps gets different" => "DPS 拿異向箭頭",
        "Dps ice" => "冰 DPS",
        "Dps order" => "DPS 順序",
        "Dps stack role" => "DPS 分傷職責",
        "Duty" => "任務",
        "East second" => "第二次在東側",
        "East wing" => "東翼",
        "Edict target" => "Edict 對象",
        "Exdeath cast1 real" => "Exdeath 第一次為真",
        "Exdeath cast2" => "Exdeath 第二次",
        "Exdeath cast3 real" => "Exdeath 第三次為真",
        "Exdeath cast4 real" => "Exdeath 第四次為真",
        "Explosion fire" => "Explosion 火",
        "Extra dynamis" => "額外 Dynamis",
        "Eye spawn" => "眼睛出現位置",
        "Faith fire" => "Fall of Faith 火",
        "Faith targets" => "Fall of Faith 對象",
        "Fire first" => "火先",
        "Fire is lie" => "火為假",
        "Fire is stack" => "火分傷",
        "Fire stack dps" => "火分傷 DPS",
        "Fire stack support" => "火分傷坦補",
        "First FAttack" => "第一次 F 攻擊",
        "First MAttack" => "第一次 M 攻擊",
        "First cyclonic pairs" => "第一次 Cyclonic Break 配對",
        "First icicle" => "第一根冰柱",
        "First jump" => "第一次跳躍",
        "First slap all on me" => "第一次 Slap Happy 全由我承受",
        "First wave cannon front" => "第一次 Wave Cannon 在前",
        "Flame on west" => "火焰在西側",
        "Flood debuffs" => "Flood 負面狀態",
        "Free water index" => "無連線水編號",
        "Friction targets" => "Friction 對象",
        "Front first" => "前方先",
        "Gaze inverted" => "視線反轉",
        "Gaze octant" => "視線方位",
        "Hello world" => "Hello World",
        "Hello world order" => "Hello World 順序",
        "Hello world type" => "Hello World 類型",
        "Ifrit corner" => "Ifrit 所在角落",
        "Image cyclonic pairs" => "分身 Cyclonic Break 配對",
        "Implosion attack" => "Implosion 攻擊",
        "In first" => "先內",
        "Inferno first" => "Inferno 先",
        "Initially steeped" => "初始 Lightsteeped",
        "Large is fire" => "大範圍為火",
        "Left order" => "左側順序",
        "Left wing" => "左翼",
        "Line ne sw" => "東北與西南連線",
        "Line number" => "排隊編號",
        "Line nw se" => "西北與東南連線",
        "Matching directions" => "相同方向",
        "Mesohigh targets" => "Mesohigh 對象",
        "Mini black hole chirality" => "小黑洞旋轉方向",
        "Mini black hole initial angle" => "小黑洞起始角度",
        "Mirror" => "鏡像",
        "Mirror octant" => "鏡子方位",
        "Mirrored" => "左右鏡像",
        "Mistral song target" => "Mistral Song 對象",
        "Monitor" => "Monitor",
        "Monitor side" => "Monitor 側",
        "Ne sw first" => "東北與西南先",
        "Neo exdeath direction" => "Neo Exdeath 方向",
        "New north" => "新北方",
        "New north A" => "新北方（A）",
        "New north B" => "新北方（B）",
        "North orbs first" => "北側球先",
        "Number" => "編號",
        "Omega FForm" => "Omega F 形態",
        "Pairs" => "配對",
        "Pattern" => "模式",
        "Player debuffs" => "玩家負面狀態",
        "Polarizing earlier" => "Polarizing 較早",
        "Position index" => "位置編號",
        "Rampart cooldown seconds" => "Rampart 冷卻秒數",
        "Rampart remaining seconds" => "Rampart 剩餘秒數",
        "Right order" => "右側順序",
        "Rotation clockwise" => "順時針旋轉",
        "Rotation index" => "旋轉編號",
        "Satin plumes first" => "第一次 Satin Plumes",
        "Satin plumes second" => "第二次 Satin Plumes",
        "Searing wind" => "Searing Wind",
        "Second FAttack" => "第二次 F 攻擊",
        "Second MAttack" => "第二次 M 攻擊",
        "Sector order" => "扇區順序",
        "Set1" => "第一組",
        "Set3" => "第三組",
        "Shape" => "形狀",
        "Shell crusher target" => "Shell Crusher 對象",
        "Sisters song targets" => "姊妹 Mistral Song 對象",
        "Slow northwest" => "西北減速",
        "Somber dance tank" => "Somber Dance 坦克",
        "Spinner rotation" => "轉盤方向",
        "Spirit taker target" => "Spirit Taker 對象",
        "Stack" => "分傷",
        "Stack targets" => "分傷對象",
        "Start quadrant" => "起始象限",
        "Start spot" => "起點",
        "Starting hp percent" => "起始 HP 百分比",
        "Starting job resources percent" => "起始職業量譜百分比",
        "Starting limit break bars" => "起始 LB 格數",
        "Starting mp percent" => "起始 MP 百分比",
        "Starting resources" => "起始資源",
        "Suparna song bearing" => "Suparna Mistral Song 方位",
        "Support lockon" => "坦補鎖定",
        "Support pairs" => "坦補配對",
        "Support stack role" => "坦補分傷職責",
        "Supports marked" => "坦補被標記",
        "Supports stack first" => "坦補先分傷",
        "Swivel cannon side" => "Swivel Cannon 側",
        "Symbol" => "符號",
        "Tether water index" => "連線水編號",
        "Thunder is lie" => "雷為假",
        "Thunder orientation flipped" => "雷方向反轉",
        "Thunder plan" => "雷配置",
        "Thunder real offset" => "真雷偏移",
        "Thunder set1" => "第一組雷",
        "Thunder set2" => "第二組雷",
        "Tower north flip" => "北塔反轉",
        "Tower soakers" => "踩塔人員",
        "Towers east" => "塔在東側",
        "Usurper north" => "希瓦・米特隆在北側",
        "Utopian stack" => "Utopian Sky 分傷",
        "Viscous" => "Viscous Aetheroplasm",
        "Water durations" => "水持續時間",
        "Wave1" => "第一波",
        "Wave1 first" => "第一波先",
        "Wave3" => "第三波",
        "Weight slot" => "Weight 位置",
        "Wind" => "風",
        "Wind corner" => "風所在角落",
        "Wounds" => "White Wound",
        "all refuse Accretion, but one DPS always has it." => "都拒絕 Accretion，但必定有一名 DPS 會獲得。",
        "all refuse Dynamis, but 6 players have to take it." => "都拒絕 Dynamis，但必須有 6 人負責。",
        "all refuse Hello World, but 2 players have to take it." => "都拒絕 Hello World，但必須有 2 人負責。",
        "all refuse Hello World, but 4 players have to take it." => "都拒絕 Hello World，但必須有 4 人負責。",
        "all refuse a stack, but 2 players have to take it." => "都拒絕分傷，但必須有 2 人負責。",
        "all refuse an extra dynamis stack, but 4 players have to take it." => "都拒絕額外一層 Dynamis，但必須有 4 人負責。",
        "all refuse the monitor, but someone has to take it." => "都拒絕 Monitor，但必須有人負責。",
        "all want Acceleration Bomb alone from Grand Cross 1, but only one player gets it." => "都指定 Acceleration Bomb 單獨來自 Grand Cross 1，但只有一人能獲得。",
        "all want Acceleration Bomb alone from Grand Cross 2, but only one player gets it." => "都指定 Acceleration Bomb 單獨來自 Grand Cross 2，但只有一人能獲得。",
        "all want Accretion, but only one DPS gets it." => "都指定 Accretion，但只有一名 DPS 能獲得。",
        "all want Allagan Field, but only 2 players get it." => "都指定 Allagan Field，但只有 2 人能獲得。",
        "all want Beyond Death, but only 2 players get it." => "都指定 Beyond Death，但只有 2 人能獲得。",
        "all want Beyond Defence, but only one player gets it." => "都指定 Beyond Defence，但只有一人能獲得。",
        "all want Compressed Water from Grand Cross 1, but only one player gets it." => "都指定 Compressed Water 來自 Grand Cross 1，但只有一人能獲得。",
        "all want Compressed Water from Grand Cross 2, but only one player gets it." => "都指定 Compressed Water 來自 Grand Cross 2，但只有一人能獲得。",
        "all want Cursed Shriek from Grand Cross 1, but only one player gets it." => "都指定 Cursed Shriek 來自 Grand Cross 1，但只有一人能獲得。",
        "all want Cursed Shriek from Grand Cross 2, but only one player gets it." => "都指定 Cursed Shriek 來自 Grand Cross 2，但只有一人能獲得。",
        "all want Fire, but only 2 players get it." => "都指定 Fire，但只有 2 人能獲得。",
        "all want Forked Lightning from Grand Cross 1, but only one player gets it." => "都指定 Forked Lightning 來自 Grand Cross 1，但只有一人能獲得。",
        "all want Forked Lightning from Grand Cross 2, but only one player gets it." => "都指定 Forked Lightning 來自 Grand Cross 2，但只有一人能獲得。",
        "all want Headwind, but only 5 players get it." => "都指定 Headwind，但只有 5 人能獲得。",
        "all want Ice, but only 2 players get it." => "都指定 Ice，但只有 2 人能獲得。",
        "all want Lightning, but only 2 players get it." => "都指定 Lightning，但只有 2 人能獲得。",
        "all want Tailwind, but only 6 players get it." => "都指定 Tailwind，但只有 6 人能獲得。",
        "all want Viscous Aetheroplasm, but only 3 players get it." => "都指定 Viscous Aetheroplasm，但只有 3 人能獲得。",
        "all want a Hello World tether, but only 4 players get it." => "都指定 Hello World 連線，但只有 4 人能獲得。",
        "all want a Luminous Hammer bait, but only 2 players get it." => "都指定 Luminous Hammer 誘導，但只有 2 人能獲得。",
        "all want a close inner tether, but only 2 players get it." => "都指定近線內側，但只有 2 人能獲得。",
        "all want a close outer tether, but only 2 players get it." => "都指定近線外側，但只有 2 人能獲得。",
        "all want a close tether, but only 4 players get it." => "都指定近線，但只有 4 人能獲得。",
        "all want a far inner tether, but only 2 players get it." => "都指定遠線內側，但只有 2 人能獲得。",
        "all want a far outer tether, but only 2 players get it." => "都指定遠線外側，但只有 2 人能獲得。",
        "all want a far tether, but only 4 players get it." => "都指定遠線，但只有 4 人能獲得。",
        "all want a stack, but only 2 players get it." => "都指定分傷，但只有 2 人能獲得。",
        "all want a tether, but only 6 players get it." => "都指定連線，但只有 6 人能獲得。",
        "all want an extra dynamis stack, but only 4 players get it." => "都指定額外一層 Dynamis，但只有 4 人能獲得。",
        "all want no debuff, but only 2 players get it." => "都指定無負面狀態，但只有 2 人能獲得。",
        "all want number 1, but only one player gets it." => "都指定編號 1，但只有一人能獲得。",
        "all want number 2, but only one player gets it." => "都指定編號 2，但只有一人能獲得。",
        "all want number 3, but only one player gets it." => "都指定編號 3，但只有一人能獲得。",
        "all want number 4, but only one player gets it." => "都指定編號 4，但只有一人能獲得。",
        "all want number 5, but only one player gets it." => "都指定編號 5，但只有一人能獲得。",
        "all want number 6, but only one player gets it." => "都指定編號 6，但只有一人能獲得。",
        "all want number 7, but only one player gets it." => "都指定編號 7，但只有一人能獲得。",
        "all want number 8, but only one player gets it." => "都指定編號 8，但只有一人能獲得。",
        "all want the Circle symbol, but only 2 players get it." => "都指定圓形，但只有 2 人能獲得。",
        "all want the Cross symbol, but only 2 players get it." => "都指定叉形，但只有 2 人能獲得。",
        "all want the Far tether, but only one player gets it." => "都指定遠線，但只有一人能獲得。",
        "all want the Near tether, but only one player gets it." => "都指定近線，但只有一人能獲得。",
        "all want the Square symbol, but only 2 players get it." => "都指定方形，但只有 2 人能獲得。",
        "all want the Triangle symbol, but only 2 players get it." => "都指定三角形，但只有 2 人能獲得。",
        "all want the first and third Howl, but only one player gets it." => "都指定第一次與第三次 Howl，但只有一人能獲得。",
        "all want the monitor, but only one player gets it." => "都指定 Monitor，但只有一人能獲得。",
        "all want the second Howl, but only one player gets it." => "都指定第二次 Howl，但只有一人能獲得。",
        "all want to be first in line, but only 3 players get it." => "都指定排第一，但只有 3 人能獲得。",
        "all want to be second in line, but only 3 players get it." => "都指定排第二，但只有 3 人能獲得。",
        "all want to be third in line, but only 2 players get it." => "都指定排第三，但只有 2 人能獲得。",
        "all want to start with Dynamis, but only 6 players get it." => "都指定起始就有 Dynamis，但只有 6 人能獲得。",
        "asked for a far tether and for a job only a close player can take." => "指定遠線，卻又指定只有近線玩家才能負責的任務。",
        "asked to eat Beyond Defence on a close outer tether, and it is taken close inner." => "指定由近線外側承受 Beyond Defence，但必須由近線內側承受。",
        "both refuse Accretion, but one healer always has it." => "兩人都拒絕 Accretion，但必定有一名補師會獲得。",
        "both want Accretion, but only one healer gets it." => "兩人都指定 Accretion，但只有一名補師能獲得。",
        "can never carry Accretion, which only ever goes to one healer and one DPS." => "無法獲得 Accretion，只有一名補師和一名 DPS 會獲得。",
        "can't all get the Hello World order and type they asked for." => "指定的 Hello World 順序和類型無法同時成立。",
        "these line and Accretion choices can't all happen in one run." => "排隊與 Accretion 的設定無法在同一次練習中全部成立。",

        "Enter your server's address in Settings first." => "請先在設定中輸入伺服器位址。",
        "Not connected to the server." => "尚未連上伺服器。",
        "Select a multiplayer-supported scenario." => "請選擇支援多人連線的練習項目。",
        "No strat available for the selected scenario/region." => "所選練習項目與地區目前沒有可用打法。",
        "A player is on a different plugin build -- everyone needs to match." => "有玩家的插件版本不同，全員版本必須一致。",
        "Take a seat in the Party panel first." => "請先在隊伍面板選位。",
        "Auto" => "隨機",
        "Random" => "隨機",
        "Support" => "坦補",
        "bot" => "模擬隊友",
        "Memory's End went off with the Oracle at 20% HP or above" => "Memory's End 結算時暗之巫女的 HP 仍有 20% 以上",
        "Absolute Zero went off with the Usurper above 20% HP" => "Absolute Zero 結算時希瓦・米特隆的 HP 仍高於 20%",
        "Absolute Zero went off with the Usurper above 20 % HP" => "Absolute Zero 結算時希瓦・米特隆的 HP 仍高於 20 %",
        "Absolute Zero went off with the Usurper above 20％ HP" => "Absolute Zero 結算時希瓦・米特隆的 HP 仍高於 20％",
        "Morn Afah went off with the Usurper's and the Oracle's HP more than 5% apart" => "Morn Afah 結算時希瓦與暗之巫女的 HP 差距超過 5%",
        "Morn Afah went off with the Usurper's and the Oracle's HP more than 5 % apart" => "Morn Afah 結算時希瓦與暗之巫女的 HP 差距超過 5 %",
        "Morn Afah went off with the Usurper's and the Oracle's HP more than 5％ apart" => "Morn Afah 結算時希瓦與暗之巫女的 HP 差距超過 5％",
        "the zone went away" => "區域已消失",
        "Fell off the shrunken floor" => "掉出縮小後的場地",

        _ => Explanation(source),
    };

    private static string? Explanation(string source) => source switch
    {
        "had vuln up debuff" => "帶有易傷",
        "tank buster" => "坦克死刑",
        "not enough mitigation for a hit with vuln up" => "帶有易傷，減傷不足",
        "not enough mitigation" => "減傷不足",
        "looked at the gaze" => "面向視線攻擊",
        "faced away from the gaze" => "背對視線攻擊",
        "Allagan Field holder died" => "持有 Allagan Field 的玩家死亡",
        "Debug kill" => "除錯擊殺",
        "Died to Sludge (stepped into a broken gaol's puddle)" => "因 Sludge 死亡（踏入破碎牢籠留下的水窪）",
        "Failed Hello World mechanic" => "Hello World 機制失敗",
        "Pandora outlived Paradise Lost" => "Paradise Lost 結算時仍未擊倒潘朵拉",
        "Primordial Crust ran out" => "Primordial Crust 已到期",
        "a Fated Burn Mark holder died" => "持有 Fated Burn Mark 的玩家死亡",
        "a dragon head kept a catch" => "龍頭仍有未接的次數",
        "a fifth Lightsteeped stack exploded" => "Lightsteeped 疊到第五層後爆炸",
        "a tower nobody took" => "無人踩塔",
        "a tower taken by fewer than two" => "踩塔人數不足兩人",
        "a tower went under-soaked" => "踩塔人數不足",
        "a tower went unsoaked" => "無人踩塔",
        "an Everlasting Light chain broke" => "Everlasting Light 連線斷裂",
        "did not leave the Hiemal Storm bait" => "未離開 Hiemal Storm 誘導位置",
        "did not move away from a Hiemal Ray drop" => "未遠離 Hiemal Ray 落點",
        "enrage" => "時間切",
        "entered a Hiemal Ray puddle" => "踏入 Hiemal Ray 水窪",
        "failed Acceleration Bomb" => "Acceleration Bomb 處理失敗",
        "hit with Meanest Existence and no Primordial Crust" => "受到 Meanest Existence 攻擊時沒有 Primordial Crust",
        "not cleansed" => "未解除",
        "stood in a dark crystal's Sinbound Blizzard cone" => "站在闇水晶的 Sinbound Blizzard 扇形範圍內",
        "the Ice Veil outlasted its cast" => "詠唱結束時尚未擊破 Ice Veil",
        "the Oracle was at 20% HP or above" => "暗之巫女的 HP 仍有 20% 以上",
        "the Usurper was above 20% HP" => "希瓦・米特隆的 HP 仍高於 20%",
        "the Usurper's and the Oracle's HP were more than 5% apart" => "希瓦與暗之巫女的 HP 差距超過 5%",
        "the boss still held its Powder Mark target: no tank swap" => "未換坦，王仍鎖定 Powder Mark 的目標",
        "the crystals were not broken before Endless Ice Age" => "未在 Endless Ice Age 前擊破水晶",
        "tower soaked by fewer than two" => "踩塔人數不足兩人",
        "tower unfilled" => "無人踩塔",
        "wind ran out uncleansed" => "風狀態到期前未解除",
        "stepped in a Sinbound Holy puddle" => "踏入 Sinbound Holy 水窪",
        "stepped in a Luminous Hammer puddle" => "踏入 Luminous Hammer 水窪",
        "stood under a feather" => "站在羽毛下方",
        "outside the eye" => "站在風眼外",
        "cleansed three Thermal Low" => "解除了三層 Thermal Low",
        "took it without Thermal Low" => "承受時沒有 Thermal Low",
        "Died to gaze (looked at the target)" => "視線攻擊致死（面向目標）",
        "Died to gaze (faced away from the target)" => "視線攻擊致死（背對目標）",
        _ => null,
    };

    public static string Text(string source)
    {
        if (Lookup(source) is { } exact) return exact;
        if (source.StartsWith("Restart failed: ", StringComparison.Ordinal))
            return $"重新開始失敗：{Detail(source[16..])}";
        if (source.StartsWith("failed: ", StringComparison.Ordinal))
            return $"失敗：{Detail(source[8..])}";
        if (source.StartsWith("the host's ", StringComparison.Ordinal))
            return $"主持人的結果：{Detail(source[11..])}";
        if (source.StartsWith("第 ", StringComparison.Ordinal) && source.IndexOf(" 段未能開始：", StringComparison.Ordinal) is > 2 and var end)
            return source[..(end + 7)] + Detail(source[(end + 7)..]);
        if (source.StartsWith("Waiting for ", StringComparison.Ordinal) && source.EndsWith(" to settle before starting...", StringComparison.Ordinal))
            return $"正在等待{Detail(source[12..^29])}結束後開始…";
        if (source.EndsWith('.'))
        {
            if (source.StartsWith("Cannot start: ", StringComparison.Ordinal)) return $"無法開始：{Detail(source[14..^1])}。";
            if (source.StartsWith("You cannot start: ", StringComparison.Ordinal)) return $"你無法開始：{Detail(source[18..^1])}。";
            if (source.StartsWith("You couldn't start: ", StringComparison.Ordinal)) return $"你無法開始：{Detail(source[20..^1])}。";
            if (source.EndsWith(" hasn't taken a seat.", StringComparison.Ordinal)) return $"{source[..^21]} 尚未選擇位置。";
            const string players = " player(s) cannot start: ";
            var split = source.IndexOf(players, StringComparison.Ordinal);
            if (split > 0 && int.TryParse(source.AsSpan(0, split), out _))
            {
                var entries = source[(split + players.Length)..^1].Split("), ", StringSplitOptions.None);
                for (var i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    var open = entry.IndexOf(" (", StringComparison.Ordinal);
                    if (open < 1) return source;
                    var reason = entry[(open + 2)..];
                    if (i == entries.Length - 1 && reason.EndsWith(')')) reason = reason[..^1];
                    entries[i] = $"{entry[..open]}（{Detail(reason)}）";
                }
                return $"有 {source[..split]} 名玩家無法開始：{string.Join("、", entries)}。";
            }
        }
        return DynamicDetail(source);
    }

    private static string Detail(string source) => Lookup(source) ?? DynamicDetail(source);

    private static string DynamicDetail(string source)
    {
        if (source.StartsWith("not in ", StringComparison.Ordinal) && Lookup(source[7..]) is { } zone) return $"不在{zone}內";
        if (source.StartsWith("already in ", StringComparison.Ordinal) && Lookup(source[11..]) is { } current) return $"已在{current}內";
        if (source.StartsWith("casting ", StringComparison.Ordinal)) return $"正在詠唱 {source[8..]}";
        if (source.EndsWith(" is still settling", StringComparison.Ordinal)) return $"正在等待{Lookup(source[..^18]) ?? source[..^18]}穩定";
        const string guard = "the session guard tripped (";
        if (source.StartsWith(guard, StringComparison.Ordinal) && source.EndsWith(')'))
        {
            var reason = source[guard.Length..^1];
            return $"已觸發連線保護（{Lookup(reason) ?? reason}）";
        }
        const string used = " was used ";
        const string unresolved = "s ago and has not resolved";
        if (source.EndsWith(unresolved, StringComparison.Ordinal) && source.IndexOf(used, StringComparison.Ordinal) is > 0 and var at)
            return $"{source[(at + used.Length)..^unresolved.Length]} 秒前使用的 {source[..at]} 尚未生效";
        const string bot = " has Debug AI bot on, which ";
        const string unsupported = " can't run on a peer's client -- they play their seat themselves";
        if (source.TrimEnd('.').EndsWith(unsupported, StringComparison.Ordinal) && source.IndexOf(bot, StringComparison.Ordinal) is > 0 and var player)
        {
            var scenario = source.TrimEnd('.')[(player + bot.Length)..^unsupported.Length];
            return $"{source[..player]} 已開啟除錯用模擬隊友，{scenario} 不支援在其他玩家的用戶端執行，請該玩家自行操作";
        }
        if (source.StartsWith("the scenario threw ", StringComparison.Ordinal) && source.EndsWith(" while loading", StringComparison.Ordinal))
            return $"載入場景時發生 {source[19..^14]}";
        if (source.EndsWith("Exception while loading", StringComparison.Ordinal)) return $"載入時發生 {source[..^14]}";
        const string solo = " does not support Solo mode";
        if (source.EndsWith(solo, StringComparison.Ordinal)) return $"{source[..^solo.Length]} 不支援單人練習";
        if (source.EndsWith(solo + ".", StringComparison.Ordinal)) return $"{source[..^(solo.Length + 1)]} 不支援單人練習。";
        const string secondWeight = " must go down in the second Weight of the Land";
        if (source.EndsWith(secondWeight, StringComparison.Ordinal)) return $"{source[..^secondWeight.Length]} 必須在第二次 Weight of the Land 時倒下";
        const string mesohigh = "Mesohigh belongs to ";
        if (source.StartsWith(mesohigh, StringComparison.Ordinal)) return $"Mesohigh 應由 {source[mesohigh.Length..]} 承受";
        const string orb = "Orb requires exactly ";
        if (source.StartsWith(orb, StringComparison.Ordinal)) return $"此球必須剛好由 {source[orb.Length..]} 承受";
        const string count = "An orb went off with ";
        const string needs = " in it; it needs ";
        if (source.StartsWith(count, StringComparison.Ordinal) && source.IndexOf(needs, StringComparison.Ordinal) is > 0 and var required)
            return $"球結算時有 {source[count.Length..required]} 人，需要 {source[(required + needs.Length)..]} 人";
        const string arrow = "Arrow soak failed: ";
        if (source.StartsWith(arrow, StringComparison.Ordinal))
        {
            var detail = source[arrow.Length..]
                .Replace("two arrows collided and vanished unused at t=", "兩個箭頭碰撞後消失，未被使用，時間 t=")
                .Replace(") and (", ") 與 (")
                .Replace(" used the arrow at ", " 使用了箭頭，位置 ")
                .Replace("the arrow at ", "箭頭位置 ")
                .Replace(" expired unused at t=", " 到期時無人使用，時間 t=")
                .Replace(" after it spawned", " 前出現")
                .Replace(" at t=", "，時間 t=")
                .Replace(" while not Confused", "，當時沒有 Confused")
                .Replace("only ", "只有 ")
                .Replace(" arrows soaked by Confused players", " 個箭頭由帶有 Confused 的玩家使用");
            return $"踩箭頭失敗：{detail}";
        }
        const string hit = " hit the Fragment of Fate";
        const string shattered = hit + " and shattered it, so the fight is lost as the bosses fall";
        if (source.EndsWith(hit, StringComparison.Ordinal)) return $"{source[..^hit.Length]} 命中 Fragment of Fate";
        if (source.EndsWith(shattered, StringComparison.Ordinal)) return $"{source[..^shattered.Length]} 擊碎 Fragment of Fate，雖然雙王倒下，仍判定失敗";

        // Action and status names come from the game. Only translate the explanation.
        if (source.EndsWith(')') && source.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var start)
        {
            var parts = source[(start + 2)..^1].Split("; ");
            var changed = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                var text = Explanation(part);
                const string stack = " players in stack";
                if (part.EndsWith(stack, StringComparison.Ordinal)) text = $"分傷人數 {part[..^stack.Length]}";
                const string lethal = "y from it, lethal inside ";
                if (part.EndsWith('y') && part.IndexOf(lethal, StringComparison.Ordinal) is > 0 and var distance)
                    text = $"距離 {part[..distance]} 碼，{part[(distance + lethal.Length)..^1]} 碼內致命";
                if (part.StartsWith("no ", StringComparison.Ordinal)) text = $"缺少 {part[3..]}";
                if (part.EndsWith(" overload", StringComparison.Ordinal)) text = $"{part[..^9]} 過載";
                if (text == null) continue;
                parts[i] = text;
                changed = true;
            }
            if (changed) return $"{source[..start]}（{string.Join("，", parts)}）";
        }
        return source;
    }
}
