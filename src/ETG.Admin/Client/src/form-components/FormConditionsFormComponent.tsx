import React from "react";
import { FormComponentProps } from "@kentico/xperience-admin-base";
import {
    Button,
    ButtonColor,
    ButtonSize,
    ButtonType,
    FormEditMode,
    FormItemWrapper,
    Input,
    MenuItem,
    Select,
} from "@kentico/xperience-admin-components";

interface FormConditionField {
    readonly value: string;
    readonly label: string;
}

interface FormCondition {
    field: string;
    operator: string;
    value: string;
}

interface FormConditionSet {
    match: "Any" | "All";
    conditions: FormCondition[];
}

interface FormConditionsProps extends FormComponentProps<string> {
    readonly fields?: FormConditionField[];
    readonly formSelected?: boolean;

    readonly pageMode?: boolean;
}

const PAGE_URL_FIELD = "PageUrl";

const PAGE_OPERATORS = [
    { value: "Equals", label: "is equal to", needsValue: true },
    { value: "Contains", label: "contains", needsValue: true },
    { value: "StartsWith", label: "starts with", needsValue: true },
    { value: "DoesNotContain", label: "does not contain", needsValue: true },
];

const PAGE_MATCH_OPTIONS = [
    { value: "Any", label: "Any page rule matches (OR)" },
    { value: "All", label: "All page rules match (AND)" },
];

const OPERATORS: { value: string; label: string; needsValue: boolean }[] = [
    { value: "Equals", label: "is equal to", needsValue: true },
    { value: "NotEquals", label: "is not equal to", needsValue: true },
    { value: "Contains", label: "contains", needsValue: true },
    { value: "DoesNotContain", label: "does not contain", needsValue: true },
    { value: "StartsWith", label: "starts with", needsValue: true },
    { value: "IsEmpty", label: "is empty", needsValue: false },
    { value: "IsNotEmpty", label: "is not empty", needsValue: false },
];

const MATCH_OPTIONS = [
    { value: "Any", label: "Any condition is met (OR)" },
    { value: "All", label: "All conditions are met (AND)" },
];

const emptyCondition = (): FormCondition => ({ field: "", operator: "", value: "" });

const parse = (json?: string | null): FormConditionSet => {
    try {
        const parsed = JSON.parse(json ?? "");
        return {
            match: parsed?.match === "All" ? "All" : "Any",
            conditions: Array.isArray(parsed?.conditions)
                ? parsed.conditions.map((c: Partial<FormCondition>) => ({
                    field: c?.field ?? "",
                    operator: c?.operator ?? "",
                    value: c?.value ?? "",
                }))
                : [],
        };
    } catch {
        return { match: "Any", conditions: [] };
    }
};

const needsValue = (operator: string) =>
    OPERATORS.find((o) => o.value === operator)?.needsValue ?? true;

export const FormConditionsFormComponent = (props: FormConditionsProps) => {
    const state = parse(props.value);
    const fields = props.fields ?? [];
    const pageMode = props.pageMode === true;
    const operators = pageMode ? PAGE_OPERATORS : OPERATORS;
    const matchOptions = pageMode ? PAGE_MATCH_OPTIONS : MATCH_OPTIONS;
    const disabled =
        props.editMode === FormEditMode.Disabled ||
        props.editMode === FormEditMode.ReadOnly;

    const rows = state.conditions.length > 0 ? state.conditions : [emptyCondition()];

    const save = (next: FormConditionSet) => {
        const conditions = next.conditions.filter((c) => c.field.length > 0);
        props.onChange?.(
            conditions.length === 0 ? "" : JSON.stringify({ match: next.match, conditions })
        );
    };

    const updateRow = (index: number, change: Partial<FormCondition>) => {
        const conditions = rows.map((row, i) =>
            i === index ? { ...row, ...change, ...(pageMode ? { field: PAGE_URL_FIELD } : {}) } : row
        );
        save({ ...state, conditions });
    };

    const removeRow = (index: number) => {
        save({ ...state, conditions: rows.filter((_, i) => i !== index) });
    };

    const [extraRows, setExtraRows] = React.useState(0);
    const visibleRows = [...rows, ...Array.from({ length: extraRows }, emptyCondition)];

    const addRow = () => setExtraRows((n) => n + 1);

    const updateVisibleRow = (index: number, change: Partial<FormCondition>) => {
        if (index < rows.length) {
            updateRow(index, change);
            return;
        }

        if (pageMode && (change.operator || change.value)) {
            setExtraRows((n) => Math.max(0, n - 1));
            save({ ...state, conditions: [...rows, { ...emptyCondition(), field: PAGE_URL_FIELD, ...change }] });
            return;
        }
        if (change.field) {
            setExtraRows((n) => Math.max(0, n - 1));
            save({ ...state, conditions: [...rows, { ...emptyCondition(), ...change }] });
        }
    };

    const removeVisibleRow = (index: number) => {
        if (index < rows.length) {
            removeRow(index);
        } else {
            setExtraRows((n) => Math.max(0, n - 1));
        }
    };

    const joinWord = state.match === "All" ? "and" : "or";

    if (!pageMode && !props.formSelected) {
        return (
            <FormItemWrapper
                label={props.label}
                explanationText="Select a form first. Its fields will be available here."
                editMode={props.editMode}
            >
                <div />
            </FormItemWrapper>
        );
    }

    const groupStyle: React.CSSProperties = {
        display: "flex",
        flexDirection: "column",
        padding: "16px",
        borderRadius: "16px",
        background: "#f3f0fb",
        border: "1px solid #e4def5",
    };

    const rowStyle: React.CSSProperties = {
        display: "grid",
        gridTemplateColumns: pageMode
            ? "minmax(0, 0.9fr) minmax(0, 2fr) 36px"
            : "minmax(0, 1.25fr) minmax(0, 0.95fr) minmax(0, 1.3fr) 36px",
        gap: "8px",
        alignItems: "center",
        padding: "12px",
        borderRadius: "12px",
        background: "#ffffff",
        boxShadow: "0 1px 2px rgba(29, 16, 64, 0.08)",
    };

    const joinStyle: React.CSSProperties = {
        display: "flex",
        alignItems: "center",
        gap: "8px",
        margin: "6px 0 6px 16px",
    };

    const joinBadgeStyle: React.CSSProperties = {
        fontSize: "11px",
        fontWeight: 700,
        letterSpacing: "0.04em",
        textTransform: "uppercase",
        color: "#6b3fd4",
        background: "#e8e1fb",
        borderRadius: "10px",
        padding: "2px 10px",
    };

    const hintStyle: React.CSSProperties = {
        fontSize: "12px",
        color: "#6f6a80",
        padding: "0 4px",
    };

    return (
        <FormItemWrapper
            label={props.label}
            explanationText={props.explanationText}
            invalid={props.invalid}
            validationMessage={props.validationMessage}
            markAsRequired={props.required}
            editMode={props.editMode}
        >
            <div style={{ display: "flex", flexDirection: "column", gap: "12px", width: "100%" }}>

                <div style={{ display: "flex", alignItems: "center", gap: "12px", flexWrap: "wrap" }}>
                    <span style={{ fontSize: "14px" }}>Start the process when</span>
                    <div style={{ minWidth: "240px", flex: "0 1 280px" }}>
                        <Select
                            value={state.match}
                            disabled={disabled}
                            onChange={(value) =>
                                save({ ...state, conditions: rows, match: value === "All" ? "All" : "Any" })
                            }
                        >
                            {matchOptions.map((o) => (
                                <MenuItem key={o.value} value={o.value} primaryLabel={o.label} />
                            ))}
                        </Select>
                    </div>
                </div>

                <div style={groupStyle}>
                    {visibleRows.map((row, index) => (
                        <React.Fragment key={index}>
                            {index > 0 && (
                                <div style={joinStyle}>
                                    <span style={joinBadgeStyle}>{joinWord}</span>
                                </div>
                            )}
                            <div style={rowStyle}>
                                {!pageMode && (
                                <Select
                                    placeholder="Select a field"
                                    value={row.field || undefined}
                                    disabled={disabled}
                                    onChange={(value) => updateVisibleRow(index, { field: value ?? "" })}
                                >
                                    {fields.map((f) => (
                                        <MenuItem key={f.value} value={f.value} primaryLabel={f.label} />
                                    ))}
                                </Select>
                                )}
                                <Select
                                    placeholder="Operator"
                                    value={row.operator || undefined}
                                    disabled={disabled || (!pageMode && !row.field)}
                                    onChange={(value) => updateVisibleRow(index, { operator: value ?? "" })}
                                >
                                    {operators.map((o) => (
                                        <MenuItem key={o.value} value={o.value} primaryLabel={o.label} />
                                    ))}
                                </Select>
                                {needsValue(row.operator) ? (
                                    <Input
                                        type="text"
                                        placeholder={pageMode ? "Page URL or path, e.g. /contact-us" : "Enter a value"}
                                        value={row.value}
                                        tooltipText={row.value.length > 20 ? row.value : undefined}
                                        disabled={disabled || (!pageMode && !row.field)}
                                        onChange={(e: React.ChangeEvent<HTMLInputElement>) =>
                                            updateVisibleRow(index, { value: e.target.value })
                                        }
                                    />
                                ) : (
                                    <span style={hintStyle}>No value needed</span>
                                )}
                                <div style={{ display: "flex", justifyContent: "center" }}>
                                    <Button
                                        type={ButtonType.Button}
                                        icon="xp-bin"
                                        title="Remove condition"
                                        color={ButtonColor.Tertiary}
                                        size={ButtonSize.S}
                                        destructive
                                        borderless
                                        disabled={disabled}
                                        onClick={() => removeVisibleRow(index)}
                                    />
                                </div>
                            </div>
                        </React.Fragment>
                    ))}

                    <div style={{ marginTop: "12px" }}>
                        <Button
                            type={ButtonType.Button}
                            icon="xp-plus"
                            label={pageMode ? "Add another page" : "Add another condition"}
                            color={ButtonColor.Tertiary}
                            size={ButtonSize.S}
                            borderless
                            disabled={disabled}
                            onClick={addRow}
                        />
                    </div>
                </div>
            </div>
        </FormItemWrapper>
    );
};
