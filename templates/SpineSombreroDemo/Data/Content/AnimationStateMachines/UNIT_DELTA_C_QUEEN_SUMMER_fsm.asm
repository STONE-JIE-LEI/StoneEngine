{
  "version": 4,
  "name": "UNIT_DELTA_C_QUEEN_SUMMER_fsm",
  "defaultState": "ASTAND",
  "parameters": [
    {"name": "ATTACK1", "type": "Trigger"}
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
    {"name": "HYPER_SKILL1", "clip": "HYPER_SKILL1"},
    {"name": "RUN", "clip": "RUN"},
    {"name": "SKILL1", "clip": "SKILL1"},
    {"name": "START", "clip": "START"}
  ],
  "transitions": [
    {"from": "ASTAND", "to": "ATTACK1", "conditions": [{"kind": "Trigger", "param": "ATTACK1"}]},
    {"from": "ATTACK1", "to": "ASTAND", "hasExitTime": true}
  ],
  "layout": {
    "ASTAND": {"x": 0, "y": 0},
    "ATTACK1": {"x": 280, "y": 0},
    "DAMAGE_A": {"x": 560, "y": 0},
    "DAMAGE_AIR_DOWN": {"x": 0, "y": 150},
    "DAMAGE_AIR_UP": {"x": 280, "y": 150},
    "DAMAGE_B": {"x": 560, "y": 150},
    "DAMAGE_DIE": {"x": 0, "y": 300},
    "DAMAGE_DOWN": {"x": 280, "y": 300},
    "DAMAGE_LANDING": {"x": 560, "y": 300},
    "DAMAGE_STAND": {"x": 0, "y": 450},
    "DAMAGE_STUN": {"x": 280, "y": 450},
    "HYPER_SKILL1": {"x": 560, "y": 450},
    "RUN": {"x": 0, "y": 600},
    "SKILL1": {"x": 280, "y": 600},
    "START": {"x": 560, "y": 600}
  }
}
