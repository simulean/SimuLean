"""The place nodes of the library models that are turned about the vertical, by the places convention.

A person at a place looks along the place's -Z (Unity), so an unturned place faces its model's front (-Z); a person on
a lying place lies along its Z, head to +Z. A place that must look elsewhere (a clinician beside a couch, a packer
facing the bench from its front) is turned: {model: {node: Unity yaw in degrees}}. export_fbx gives each such node
that turn (authored Rz = -yaw: Unity mirrors X on import), so a re-export keeps what the library's FBX hold;
PlaceConventionTests checks the library against the convention.
"""

PLACE_TURNS = {
    'AnteroomTrolleyWall': {'Place_Staff_Work_0': 90},
    'ConsultationBox': {'Place_Staff_Sit_0': 180, 'Place_Companion_Sit_0': -55},
    'BaggageScreener': {'Place_Staff_Work_0': 180},
    'CheckInDesk': {'Place_Occupant_Stand_0': 180},
    'CheckoutTill': {'Place_Occupant_Stand_0': 180},
    'CrosscutSaw': {'Place_Staff_Work_0': 180},
    'FoldingTable': {'Place_Staff_Work_0': 143},
    'LinenLoadingTable': {'Place_Staff_Work_0': -143},
    'SelfCheckout': {'Place_Occupant_Stand_0': 180, 'Place_Staff_Work_0': 90},
    'TumbleDryer': {'Place_Staff_Work_0': 180},
    'WashingMachine': {'Place_Staff_Work_0': 180},
    'CTGantry': {'Place_Staff_Work_0': -90, 'Place_Staff_Stand_1': 90},
    'DecantStation': {'Place_Staff_Work_0': 180},
    'G2PStation': {'Place_Staff_Work_0': 180},
    'MarriageStation': {'Place_Staff_Work_0': 180},
    'PackingBench': {'Place_Staff_Work_0': 180},
    'PackingBenchSingle': {'Place_Staff_Work_0': 180},
    'PickingStation': {'Place_Staff_Work_0': 180},
    'UnpackingStation': {'Place_Staff_Work_0': 180},
    'EdTreatmentBay': {'Place_Staff_Work_0': 90, 'Place_Companion_Sit_0': -90},
    'PacuBay': {'Place_Staff_Work_0': 90, 'Place_Companion_Sit_0': -90},
    'PreOpBay': {'Place_Staff_Work_0': 90, 'Place_Companion_Sit_0': -90},
    'HospitalDoor': {'Place_Occupant_Stand_0': 180},
    'Seat_Row': {'Place_Occupant_Sit_0': -90},
    'ReceptionDesk': {'Place_Occupant_Stand_0': 180, 'Place_Occupant_Stand_1': 180},
    'Theatre': {'Place_Staff_Work_0': -90, 'Place_Staff_Work_1': 90, 'Place_Staff_Work_2': 139,
                'Place_Staff_Stand_4': -150},
    'XRayRoom': {'Place_Staff_Work_0': -90, 'Place_Staff_Stand_1': 90, 'Place_Occupant_Stand_1': 180},
}
