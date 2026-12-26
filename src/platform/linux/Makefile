ifneq ($(abspath $(dir $(lastword $(MAKEFILE_LIST)))),$(CURDIR))
$(error run it from its folder: make -C src/platform/linux [VEHICLE=src/nighthawk/rocket] [NAMESPACE=nighthawk])
endif

VEHICLE ?= src/nighthawk/rocket
NAMESPACE ?= nighthawk

ROOT := ../../..
FOLDER := $(ROOT)/$(VEHICLE)
MANIFEST := $(wildcard $(FOLDER)/*_manifest.yaml)
OUT := $(ROOT)/build
GEN := $(OUT)/gen
TREE := $(GEN)/$(NAMESPACE)/$(notdir $(abspath $(FOLDER)))
RID := linux-$(if $(filter aarch64 arm64,$(shell uname -m)),arm64,x64)
RELEASE := $(ROOT)/build/release/$(RID)/ctrlgen
PUBLISHED := $(ROOT)/build/publish/$(RID)/ctrlgen
CTRLGEN := $(if $(wildcard $(RELEASE)),$(RELEASE),$(PUBLISHED))
OBJ := $(OUT)/obj/linux/$(NAMESPACE)
EXE := $(OUT)/exe/$(NAMESPACE)

COMPILE = $(CXX) -I$(FOLDER) -I$(ROOT)/src -I. -I$(GEN) -MMD -MP -O2 -g -Wall -Wextra -std=c++20 -fno-exceptions -fno-rtti

MAKEFLAGS += --no-builtin-rules
.PRECIOUS: $(OBJ)/main/%.o
.PHONY: all model nodes clean FORCE

define record
$(shell mkdir -p $(@D))$(file >$@.new,$(1))
@if cmp -s $@.new $@; then rm $@.new; else mv $@.new $@; fi
endef

all: model
	@$(MAKE) --no-print-directory nodes

clean:
	rm -rf $(OBJ) $(EXE)

MODEL := $(shell find $(FOLDER) -name '*.yaml')
GENERATOR := $(shell find $(ROOT)/tools/ctrlgen -name '*.cs' -o -name '*.csproj') $(ROOT)/tools/Directory.Build.props $(ROOT)/tools/scripts/publish.sh

model: $(TREE).stamp

$(PUBLISHED): $(GENERATOR)
	env -i PATH="$$PATH" HOME="$$HOME" $${OPENSSL_FORCE_FIPS_MODE+OPENSSL_FORCE_FIPS_MODE="$$OPENSSL_FORCE_FIPS_MODE"} $(ROOT)/tools/scripts/publish.sh $(RID)
	@touch $@

$(TREE).ctrlgen: FORCE
	$(call record,$(abspath $(CTRLGEN)))

$(TREE).stamp: $(MODEL) $(CTRLGEN) $(TREE).ctrlgen
	@[ -n "$(MANIFEST)" ] || { echo "no manifest in $(VEHICLE)"; exit 1; }
	cd $(ROOT) && $(abspath $(CTRLGEN)) "$(abspath $(MANIFEST))" -o "$(abspath $(GEN))" -n $(NAMESPACE)
	@touch $@

SOURCES := $(shell find $(FOLDER)/blocks $(FOLDER)/nodes/*/blocks -name '*.cpp' 2>/dev/null)
PLATFORM := $(filter-out Main.cpp,$(wildcard *.cpp)) $(shell find boards/$(NAMESPACE) -name '*.cpp' 2>/dev/null)
GENERATED := $(shell find $(TREE) -name '*.cpp' 2>/dev/null)
NODES := $(patsubst $(TREE)/%/Program.h,%,$(wildcard $(TREE)/*/Program.h))
OBJECTS := $(SOURCES:$(FOLDER)/%.cpp=$(OBJ)/vehicle/%.o) $(PLATFORM:%.cpp=$(OBJ)/platform/%.o) $(GENERATED:$(GEN)/%.cpp=$(OBJ)/gen/%.o)

nodes: $(NODES:%=$(EXE)/%)
	@[ -z "$(NODES)" ] || for f in $(EXE)/* $(OBJ)/main/*; do case " $(NODES:%=$(EXE)/%) $(NODES:%=$(OBJ)/main/%.o) $(NODES:%=$(OBJ)/main/%.d) " in *" $$f "*) ;; *) [ ! -f "$$f" ] || rm -f "$$f" ;; esac; done

$(EXE)/%: $(OBJ)/main/%.o $(OBJ)/$(NAMESPACE).a
	@mkdir -p $(@D)
	$(CXX) $^ -o $@

$(OBJ)/$(NAMESPACE).a: $(OBJECTS) $(OBJ)/objects.list
	@rm -f $@
	$(AR) rcs $@ $(OBJECTS)

$(OBJ)/objects.list: FORCE
	$(call record,$(OBJECTS))

$(OBJECTS) $(NODES:%=$(OBJ)/main/%.o): Makefile $(OBJ)/compile.flags

$(OBJ)/compile.flags: FORCE
	$(call record,$(COMPILE))

FORCE:

$(OBJ)/main/%.o: Main.cpp
	@mkdir -p $(@D)
	$(COMPILE) -I$(TREE)/$* -DCONTROL_NODE=$(NAMESPACE)::$* -c $< -o $@

$(OBJ)/platform/%.o: %.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

$(OBJ)/gen/%.o: $(GEN)/%.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

$(OBJ)/vehicle/%.o: $(FOLDER)/%.cpp
	@mkdir -p $(@D)
	$(COMPILE) -c $< -o $@

-include $(OBJECTS:.o=.d) $(NODES:%=$(OBJ)/main/%.d)
