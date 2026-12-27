"""Validate the curated catalog and render a standalone, offline reading companion.

No browser, network, third-party code or private source is required. Optional local
checks compare identities, without storing player settings or private game data.
"""

import argparse
import collections
import json
from pathlib import Path
import re
import unicodedata
from urllib.parse import urlsplit

ROOT = Path(__file__).resolve().parents[1]
GUIDES = ROOT / "src" / "NightreignCompanion.App" / "Guides"
LOCAL = ROOT / "local" / "knowledge"
OUTPUT = ROOT / "local" / "validation" / "community-guide.html"
HOSTS = {
    "www.bilibili.com", "www.youtube.com", "eip.gg", "mobalytics.gg",
    "www.gamersky.com", "www.3dmgame.com", "www.reddit.com", "wiki.biligame.com",
    "eldenring.wiki.gg", "en.bandainamcoent.eu",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def normalize(value):
    label = re.sub(r"\s+", "", unicodedata.normalize("NFKC", value))
    if not label.startswith("【"):
        label = re.sub(r"\+[1-4]$", "", label)
    return label.replace("“", '"').replace("”", '"')


def unique(rows, key):
    values = {x[key]: x for x in rows}
    require(len(rows) == len(values), f"Duplicate {key}")
    return values


def local_checks(builds, traits, references, rules):
    catalog = read(LOCAL / "live-item-catalog.json")
    relics = read(LOCAL / "relic-observation" / "catalog.json")
    require(catalog["build"] == relics["build"], "Mixed builds")
    names = {(r["nameZhHans"], r["family"]) for r in catalog["weapons"]}
    labels = {normalize(r["nameZhHans"]) for r in catalog["effects"] if r["nameZhHans"]}
    fixed = {(r["aliases"][0], "红蓝黄绿"[r["color"]]) for r in relics["relics"]
             if not r["deep"] and r["effectCount"] > 0 and r["color"] in range(4)
             and "情景" not in r["aliases"][0] and r["aliases"][0] != "Antique"}
    keys = {(w, b["Family"]) for b in builds for w in b["Keys"] + b.get("Examples", [])}
    starters = [(item["Name"], item["Family"]) for item in rules["Starters"].values()]
    require(len(starters) == 10, "Initial inventory coverage changed")
    require((keys | set(starters)) <= names, "Weapon identity mismatch " + str((keys | set(starters)) - names))
    missing = [r["Id"] for r in traits.values() if not all(normalize(x) in labels for x in r["Labels"])]
    require(not missing, "Unmatched trait labels " + str(missing))
    expected = {(x["Title"], x["Color"]) for x in references if x.get("Color")}
    require(expected == fixed, "Named relic or color mismatch " + str(expected ^ fixed))
    print(f"Local checks passed for {len(keys)} named alternatives, 10 starters, {len(traits)} effect rules and {len(fixed)} fixed relics.")


def validate(data, local):
    builds, sources = data["Builds"], data["Reading"]
    refs, traits = unique(sources, "Id"), unique(data["Traits"], "Id")
    roles = {b["Role"] for b in builds}
    unique(sources, "Url")
    require(len(roles) == 10 and len({(b["Role"], b["Name"]) for b in builds}) == len(builds), "Roles or builds")
    require(min(collections.Counter(b["Role"] for b in builds).values()) >= 8, "Role has fewer than 8 branches")
    for r in sources:
        url = urlsplit(r["Url"])
        require(url.scheme == "https" and url.netloc in HOSTS, "Unexpected origin " + r["Id"])
        require(r["Role"] in roles or r["Role"] == "", "Unknown source role")
        require(all(r[k].strip() for k in ("Id", "Title", "Note", "Kind", "Site")), "Incomplete note")
        chapters = r.get("Chapters", {})
        require(set(chapters) <= roles, "Invalid chapter role")
        if r["Kind"] == "视频":
            require(r.get("Author") and r.get("Published"), "Missing video credits " + r["Id"])
        segments, episodes = r.get("Segments", {}), r.get("Episodes", {})
        duration = r.get("Duration", 86400)
        require(0 < duration <= 86400, "Invalid duration")
        if "Start" in r or chapters or segments or episodes:
            require(r["Kind"] == "视频" and all(isinstance(t, int) and 0 <= t < duration
                    for t in [*chapters.values(), *segments.values(), r.get("Start", 0)]), "Invalid chapter time")
            require(not (episodes and (segments or chapters)) and set(segments).isdisjoint(chapters),
                    "Ambiguous video markers")
            require(not episodes or (url.netloc == "www.bilibili.com" and not url.query and
                    set(episodes) <= {b.get("Boss") for b in sources} and
                    all(0 < e["Part"] < 100 and e["Seconds"] > 0 for e in episodes.values())), "Invalid episode")
        if "Color" in r:
            require(r["Color"] in ("红", "蓝", "黄", "绿") and r["Obtain"] and set(r["Focus"]) <= traits.keys(),
                    "Missing fixed relic details " + r["Id"])
    for build in builds:
        family = build["Family"]
        links = [refs[i] for i in build["Sources"]]
        require({"视频", "资料"} <= {x["Kind"] for x in links} and
                any(x["Kind"] in ("图文", "讨论") for x in links), "Build is missing a reference")
        require(all(x["Role"] == build["Role"] for x in links), "Reference has an unrelated role")
        require(len(set(build["Goals"])) >= 3 and build["Early"] and build["Fallback"], "Incomplete priorities")
        if "Technique" in build:
            require(build["Keys"] and build["Technique"].strip() and not build.get("Pair"),
                    "A conditional technique must have an explicit carrier")
        solo = {**build, **build.get("Solo", {})}
        require(set(build.get("Solo", {})) <= {"Goals", "Support", "Tactic", "Early", "Fallback"}, "Unexpected solo overrides")
        require(len(set(solo["Goals"])) >= 3 and
                not {"share", "study", "teamGuard", "rescue", "contact", "aggro", "flaskTeam"}.intersection(solo["Goals"]),
                "Cooperative-only solo goal")
        text = " ".join([solo["Tactic"], solo["Early"], solo["Fallback"], *solo["Support"],
                         *(traits[k].get("SoloNote", traits[k]["Note"]) for k in solo["Goals"])])
        require(not any(x in text for x in ("队友", "队伍", "全队", "团队", "跟队", "我方人物")), "Solo instruction requires teammates")
        for key in set(build["Goals"] + solo["Goals"]):
            t = traits[key]
            require(t.get("Role", build["Role"]) == build["Role"] and
                    t.get("Family", family) in (family, build.get("Partner")), f"Invalid goal {key}")
    bosses = {r["Boss"] for r in sources if r.get("Boss")}
    rules = data["Expedition"]
    require(len(bosses) == 10 and bosses == set(rules["Lords"]), "Not all nightlords covered")
    require(roles == set(rules["Starters"]), "Different starter and build roles")
    require(all(set(b.get("KeyItems", [])) <= rules["Supplies"].keys() for b in builds),
            "Missing kit item")
    require(all(isinstance(v, str) for v in [*rules["Lords"].values(), *rules["Supplies"].values()]),
            "Invalid counter affinity")
    for boss in bosses:
        require({"资料", "视频"} <= {r["Kind"] for r in sources if r.get("Boss") == boss}, "Nightlord gap")
    if local:
        local_checks(builds, traits, sources, rules)
    shortcuts = [sum(len(r.get(name, {})) for name in ("Segments", "Episodes", "Chapters")) or int("Start" in r) for r in sources]
    timed = sum(bool(n) for n in shortcuts)
    print(f"{len(builds)} builds, {len(sources)} unique links, {timed} with {sum(shortcuts)} chapter or episode links, "
          f"{len(traits)} effect rules. {dict(collections.Counter(x['Kind'] for x in sources))}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--local", action="store_true", help="Also compare private identity and color catalogs")
    parser.add_argument("--check-only", action="store_true")
    args = parser.parse_args()
    data = {key: read(GUIDES / (key + ".json")) for key in ("Builds", "Reading", "Traits", "Expedition")}
    validate(data, args.local)
    if args.check_only:
        return
    page = Path(__file__).with_name("CommunityGuide.html").read_text(encoding="utf-8")
    require(page.count("__COMMUNITY_JSON__") == 1, "Missing data placeholder")
    payload = json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("<", r"\u003c")
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT.write_text(page.replace("__COMMUNITY_JSON__", payload), encoding="utf-8")
    print(OUTPUT)


if __name__ == "__main__":
    main()
