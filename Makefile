# Builds the demo: ctrlgen generates each model's C++ into build/gen as the first step, then the demo, the tests and an exe per node the vehicle's manifest lists compile, and the vehicle's link budget is checked.
#
# Usage: make [-j], make CXX=clang++, or make clean

SRC := src_demo
OUT := build
GEN := $(OUT)/gen
OBJ := $(OUT)/obj
EXE := $(OUT)/exe/Linux

MANIFEST := $(SRC)/Rocket_manifest.yaml
VEHICLE := Rocket
CHECK := $(SRC)/platform/linux/tests/configs/Check_manifest.yaml

CPPFLAGS := -I$(SRC) -I$(GEN) -MMD -MP
CXXFLAGS := -O2 -g -Wall -Wextra -std=c++20 -fno-exceptions -fno-rtti

.DELETE_ON_ERROR:
.SECONDEXPANSION:
.PHONY: all clean

all: $(EXE)/Demo/Demo $(EXE)/Tests/Tests $(OUT)/budget/$(notdir $(MANIFEST:.yaml=.txt)) compile_commands.json

clean:
	rm -rf $(GEN) $(OBJ) $(OUT)/exe $(OUT)/budget compile_commands.json

# Generation: each model again whenever one of its files or ctrlgen's sources change; ctrlgen leaves an unchanged file's timestamp alone, so only what includes a changed header recompiles.
CTRLGEN := $(shell find tools/ctrlgen tools/Directory.Build.props \( -name '*.cs' -o -name '*.csproj' -o -name '*.props' \))
CHECK_MODELS := $(shell find $(dir $(CHECK)) -name '*.yaml' -o -name '*.gen')
DEMO_MODELS := $(filter-out $(CHECK_MODELS),$(shell find $(SRC) -name '*.yaml' -o -name '*.gen'))

$(GEN)/demo.stamp: $(DEMO_MODELS) $(CTRLGEN)
	tools/scripts/generate.sh $(MANIFEST) Demo
	@touch $@

$(GEN)/check.stamp: $(CHECK_MODELS) $(CTRLGEN)
	tools/scripts/generate.sh $(CHECK) Check
	@touch $@

# The vehicle's nodes, from the model.json ctrlgen writes; make generates both models to remake this file, then reads it, so nothing compiles before generation is done.
$(GEN)/nodes.mk: $(GEN)/demo.stamp $(GEN)/check.stamp
	@python3 -c 'import json, sys; print("NODES :=", " ".join(json.load(open(sys.argv[1]))["vehicle"]["nodes"]))' $(GEN)/demo/model.json > $@

ifneq ($(MAKECMDGOALS),clean)
include $(GEN)/nodes.mk
endif

# The link budget of each service whose entry names a limit, which fails the build past it.
$(OUT)/budget/%.txt: $(GEN)/demo.stamp
	tools/scripts/budget.sh $(MANIFEST)

# Sources: the portable runtime and the Linux platform beneath every program, then each program's own.
BASE := $(wildcard $(SRC)/runtime/*.cpp) $(addprefix $(SRC)/platform/linux/,Platform.cpp Udp.cpp Shared.cpp)
CALCS := $(wildcard $(SRC)/calc/*.cpp $(SRC)/nodes/*/calc/*.cpp $(SRC)/platform/linux/boards/pyro/*.cpp)
DEMO := $(BASE) $(CALCS) $(wildcard $(SRC)/sim/*.cpp) $(SRC)/platform/linux/Main.cpp
TESTS := $(BASE) $(wildcard $(SRC)/platform/linux/tests/*.cpp $(SRC)/platform/linux/tests/configs/nodes/*/calc/*.cpp) $(SRC)/calc/Fresh.cpp
NODE := $(BASE) $(CALCS)

objects = $(patsubst $(SRC)/%.cpp,$(OBJ)/$(1)/%.o,$(2))
DEMO_OBJS := $(call objects,Demo,$(DEMO))
TESTS_OBJS := $(call objects,Tests,$(TESTS))
NODE_OBJS := $(call objects,$(VEHICLE),$(NODE))
NODE_EXES := $(foreach node,$(NODES),$(EXE)/$(VEHICLE)/$(node)/$(node))
OBJS := $(DEMO_OBJS) $(TESTS_OBJS) $(NODE_OBJS) $(NODES:%=$(OBJ)/$(VEHICLE)/%/NodeMain.o)

# Each node's exe shares every calc and the pyro board, which the linker drops where the node runs none of it, and names its own program.
$(OBJ)/Demo/%.o: DEFINES = -DCONTROL_PROGRAM=\"sim/Program.h\"
$(OBJ)/$(VEHICLE)/%.o: CXXFLAGS += -ffunction-sections -fdata-sections
$(OBJ)/$(VEHICLE)/%/NodeMain.o: DEFINES = -DCONTROL_PROGRAM=\"demo/$*/Program.h\"

all: $(NODE_EXES)

$(EXE)/Demo/Demo: $(DEMO_OBJS)
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@

$(EXE)/Tests/Tests: $(TESTS_OBJS)
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@ -lz

$(NODE_EXES): $(NODE_OBJS) $(OBJ)/$(VEHICLE)/$$(@F)/NodeMain.o
	@mkdir -p $(@D)
	$(CXX) $(CXXFLAGS) $^ -o $@ -Wl,--gc-sections

# A compile, which also writes the line compile_commands.json gives an editor for its source.
compile = $(CXX) $(CPPFLAGS) $(CXXFLAGS) $(DEFINES) -c $< -o $@
json = $(subst ",\",$(subst \,\\,$(1)))
define build
@mkdir -p $(@D)
$(compile)
@printf '%s\n' '{ "directory": "$(CURDIR)", "file": "$<", "command": "$(call json,$(compile))" }' > $(@:.o=.json)
endef

$(OBJ)/Demo/%.o: $(SRC)/%.cpp
	$(build)

$(OBJ)/Tests/%.o: $(SRC)/%.cpp
	$(build)

$(OBJ)/$(VEHICLE)/%.o: $(SRC)/%.cpp
	$(build)

$(OBJ)/$(VEHICLE)/%/NodeMain.o: $(SRC)/platform/linux/NodeMain.cpp
	$(build)

compile_commands.json: $(OBJS)
	@{ echo '['; sed '$$!s/$$/,/' $(OBJS:.o=.json); echo ']'; } > $@

-include $(OBJS:.o=.d)
