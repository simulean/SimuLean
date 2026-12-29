"""The MILP of milp_order.py, told also of the work that is not ready yet: a vehicle can go where a load is about to be, or keep
away from a trip that would make it miss one."""

from milp_order import milp_order, serve

if __name__ == "__main__":
    serve(milp_order, parameters={"tasks": 6, "nodes": 2000}, reads=["announced"])
