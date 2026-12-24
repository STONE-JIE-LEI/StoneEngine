{
  "version": 4,
  "name": "UNIT_C_JOO_SHI_YOON_AP_SUMMER_fsm",
  "defaultState": "ASTAND",
  "parameters": [
    {"name": "PASSIVE_ATTACK", "type": "Trigger"}
  ],
  "states": [
    {"name": "ASTAND", "clip": "ASTAND"},
    {"name": "ATTACK1", "clip": "ATTACK1"},
    {"name": "DAMAGE_A", "clip": "DAMAGE_A"},
    {"name": "DAMAGE_AIR_DOWN", "clip": "DAMAGE_AIR_DOWN"},
    {"name": "DAMAGE_AIR_UP", "clip": "DAMAGE_AIR_UP"},
    {"name": "DAMAGE_B", "clip": "DAMAGE_B"},
    {"name": "DAMAGE_DIE", "clip": "DAMAGE_DIE"},
    {"name": "DAMAGE_DOWN", "clip": "DAMAGE_DOWN"},
    {"name": "DAMAGE_LANDING", "clip": "DAMAGE_LANDING"},
    {"name": "DAMAGE_STAND", "clip": "DAMAGE_STAND"},
    {"name": "DAMAGE_STUN", "clip": "DAMAGE_STUN"},
    {"name": "HYPER_SKILL_1", "clip": "HYPER_SKILL_1"},
    {"name": "PASSIVE", "clip": "PASSIVE"},
    {"name": "PASSIVE_ATTACK", "clip": "PASSIVE_ATTACK"},
    {"name": "PASSIVE_END", "clip": "PASSIVE_END"},
    {"name": "PASSIVE_LOOP", "clip": "PASSIVE_LOOP"},
    {"name": "RA_PASSIVE", "clip": "RA_PASSIVE"},
    {"name": "RUN", "clip": "RUN"},
    {"name": "SKILL1", "clip": "SKILL1"},
    {"name": "START", "clip": "START"}
  ],
  "transitions": [
    {"from": "ASTAND", "to": "PASSIVE_ATTACK", "conditions": [{"kind": "Trigger", "param": "PASSIVE_ATTACK"}]},
    {"from": "PASSIVE_ATTACK", "to": "ASTAND", "hasExitTime": true}
  ],
  "layout": {
    "ASTAND": {"x": 0, "y": 0},
    "ATTACK1": {"x": 301.983, "y": 598.278},
    "DAMAGE_A": {"x": 560, "y": 0},
    "DAMAGE_AIR_DOWN": {"x": 0, "y": 150},
    "DAMAGE_AIR_UP": {"x": 280, "y": 150},
    "DAMAGE_B": {"x": 560, "y": 150},
    "DAMAGE_DIE": {"x": 0, "y": 300},
    "DAMAGE_DOWN": {"x": 280, "y": 300},
    "DAMAGE_LANDING": {"x": 560, "y": 300},
    "DAMAGE_STAND": {"x": 0, "y": 450},
    "DAMAGE_STUN": {"x": 280, "y": 450},
    "HYPER_SKILL_1": {"x": 560, "y": 450},
    "PASSIVE": {"x": 0, "y": 600},
    "PASSIVE_ATTACK": {"x": 89.907, "y": -153.401},
    "PASSIVE_END": {"x": 560, "y": 600},
    "PASSIVE_LOOP": {"x": 0, "y": 750},
    "RA_PASSIVE": {"x": 280, "y": 750},
    "RUN": {"x": 281.915, "y": 8.482},
    "SKILL1": {"x": 0, "y": 900},
    "START": {"x": 280, "y": 900}
  }
}
