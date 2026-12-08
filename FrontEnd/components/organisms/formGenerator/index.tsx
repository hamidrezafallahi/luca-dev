"use client";

import React, {
  useEffect,
  useRef,
  useTransition,
} from 'react';

import {
  useLocale,
  useTranslations,
} from 'next-intl';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import {
  RegisterOptions,
  SubmitHandler,
  useForm,
} from 'react-hook-form';

import { Button } from '@components/atoms/defaultElements/customButton';
import {
  HERO_REQUEST_LIMIT,
  HERO_STUDIO_CHANGES,
  studioMediaUploads,
  validateStudioItems,
  type StudioPreset,
} from '@components/templates/admin/landing/heroStudioDraft';
import { normalizeHeroDisplayType } from '@lib/heroContract';
import {
  saveEntity,
  SaveEntityResponse,
} from '@lib/saveEntity';

import FormFieldRenderer from './formFieldRenderer';
import FormHeader from './formHeader';
import {
  FormField,
  FormGeneratorProps,
} from './type';
import { describeThrown } from '@lib/apiError';

const HERO_BASE_MEDIA_FIELDS = new Set([
  'bannerUrl', 'mobileBannerUrl', 'videoUrl', 'mobileVideoUrl',
  'removeMobileBanner', 'removeMobileVideo', 'removeVideo',
]);
const HERO_BASE_CONTENT_FIELDS = new Set([
  'bannerTitle', 'bannerDescription', 'firstUrl', 'secondUrl',
  'secondUrlTextFa', 'secondUrlTextEn', 'titleOpacity',
]);

export default function FormGenerator({
  entityFormConfig,
  defaultValues,
  embedded = false,
}: FormGeneratorProps) {
  const [isPending, startTransition] = useTransition();
  const saving = useRef(false);
  const locale = useLocale();
  const route = useRouter();
  const t = useTranslations();
  const {
    register,
    handleSubmit,
    formState: { errors },
    setValue,
    getValues,
    resetField,
    reset,
    watch,
    trigger,
    setError,
    clearErrors,
  } = useForm({ mode: "onBlur", defaultValues });

  let formFields: FormField[] = [];
  let parseError = false;
  if (entityFormConfig?.formFieldsJson) {
    try {
      formFields = JSON.parse(entityFormConfig.formFieldsJson);
    } catch {
      parseError = true;
    }
  }

  if (!entityFormConfig?.formFieldsJson || parseError) {
    return (
      <div className={embedded ? 'flex flex-col gap-4' : 'admin-page'}>
        <div className="admin-panel admin-empty">
          <p className="admin-empty-title">
            {parseError
              ? t("admin.formParseError")
              : t("admin.formLoadError")}
          </p>
          <Link
            href={`/${locale}/admin/${entityFormConfig?.endPoint ?? ""}`}
            className="admin-btn mt-2"
          >
            {t("general.back")}
          </Link>
        </div>
      </div>
    );
  }

  const displayName =
    locale !== "fa"
      ? entityFormConfig.englishDisplayName
      : entityFormConfig.persianDisplayName;
  const isEdit = Boolean(defaultValues?.id);
  const studioField = formFields.find((field) => field.Type === 'heroStudio');
  const studioType = studioField ? normalizeHeroDisplayType(watch(studioField.Name)) : undefined;
  const showsOriginalVideo = studioType === undefined || studioType === 'legacy' || studioType === 'video';

  // Adjacent fields with the same configured group share one section. Configs
  // without groups keep their original two-column layout and field order.
  const studioDisplayOrder = (field: FormField) => {
    if (!studioField) return 0;
    if (field === studioField) return -1;
    return HERO_BASE_MEDIA_FIELDS.has(field.Name) ? 1 : 0;
  };
  const orderedFields = formFields
    .filter((field) => field.Type !== 'hidden' && (showsOriginalVideo || !/video/i.test(field.Name) || !HERO_BASE_MEDIA_FIELDS.has(field.Name)))
    .sort((a, b) => studioDisplayOrder(a) - studioDisplayOrder(b) || (a.Order || 0) - (b.Order || 0))
    .map((field) => studioField && (HERO_BASE_MEDIA_FIELDS.has(field.Name) || HERO_BASE_CONTENT_FIELDS.has(field.Name))
      ? {
          ...field,
          Caption: t(`admin.heroStudio.field.${field.Name}`),
          PlaceHolder: field.Type === 'file' || field.Type === 'video'
            ? t(`admin.heroStudio.field.${field.Name}`)
            : field.PlaceHolder,
          Help: t.has(`admin.heroStudio.fieldHelp.${field.Name}`) ? t(`admin.heroStudio.fieldHelp.${field.Name}`) : undefined,
        }
      : field);
  const fieldGroups: { label: string; fields: FormField[] }[] = [];
  for (const field of orderedFields) {
    const configLabel = (locale === 'fa' ? field.GroupFa : field.GroupEn) || '';
    const label = field.Type === 'heroStudio' ? t('admin.heroStudio.title')
      : configLabel || (studioField && HERO_BASE_MEDIA_FIELDS.has(field.Name) ? t('admin.heroStudio.originalMedia')
        : studioField && HERO_BASE_CONTENT_FIELDS.has(field.Name) ? t('admin.heroStudio.originalContent') : '');
    const last = fieldGroups[fieldGroups.length - 1];
    if (label && last?.label === label) last.fields.push(field);
    else fieldGroups.push({ label, fields: [field] });
  }

  const getValidationRules = (field: FormField): RegisterOptions => {
    const rules: RegisterOptions = {};
    if (field.Type === "number" || field.Type === "price") {
      rules.valueAsNumber = true;
    }
    field.Rules?.forEach((r) => {
      // Range rules (e.g. hero title opacity 0..100); the API checks them again.
      if ((r.Rule === "min" || r.Rule === "max") && r.Condition !== undefined && r.Condition !== null) {
        const limit = Number(r.Condition);
        if (Number.isFinite(limit)) rules[r.Rule] = { value: limit, message: r.Message };
      }
      if (r.Rule === "required" && r.Condition) {
        // Stored rule texts may be English; the form always speaks the page's language.
        rules.required =
          locale === 'fa' && !/[\u0600-\u06FF]/.test(r.Message ?? '')
            ? t('common.fieldRequired')
            : r.Message || t('common.fieldRequired');
      }
    });
    return rules;
  };

  const coerceFieldValue = (field: FormField, raw: unknown) => {
    if (field.Type === "checkbox") {
      return Boolean(raw);
    }
    if (field.Type === "number" || field.Type === "price") {
      if (raw === "" || raw === null || raw === undefined) return undefined;
      const n = typeof raw === "number" ? raw : Number(raw);
      return Number.isFinite(n) ? n : undefined;
    }
    if (field.Name === 'heroItemSlideIds' || field.Name === 'heroDisplayType') {
      if (raw === null || raw === undefined) return undefined;
      if (Array.isArray(raw)) return raw.join(',');
      return String(raw);
    }
    if (studioField && field.Name !== 'firstUrl' && HERO_BASE_CONTENT_FIELDS.has(field.Name) && typeof raw === 'string') {
      return raw;
    }
    if (typeof raw === "string" && raw.length === 0) return undefined;
    return raw;
  };

  // Marks each refused field under its input; the toast carries the backend's explanation.
  const describeSaveError = (res: SaveEntityResponse | undefined) => {
    res?.fieldErrors?.forEach((fe) => {
      const field = formFields.find(
        (f) => f.Name.toLowerCase() === fe.field.toLowerCase(),
      );
      if (field) setError(field.Name, { type: 'server', message: fe.message });
    });
    return res?.error || t('common.saveFailed');
  };

  const handleAddOrUpdateRecord: SubmitHandler<any> = async (data) => {
    if (saving.current) return;
    const cleanedData: any = {
      id: data["id"] ? Number(data["id"]) : undefined,
    };
    formFields.forEach((field) => {
      if (field.Type === "json" && data[field.Name]) {
        cleanedData[field.Name] = JSON.stringify(data[field.Name]);
      } else if ((field.Type === "file" || field.Type === "video") && !(data[field.Name] instanceof File)) {
        // Existing media URLs are preview values, not replacement uploads.
        cleanedData[field.Name] = undefined;
      } else {
        cleanedData[field.Name] = coerceFieldValue(field, data[field.Name]);
      }
    });
    const studioUpload = studioField ? studioMediaUploads(data[HERO_STUDIO_CHANGES]) : null;
    if (studioField && studioUpload?.presets.length) {
      for (const { preset } of studioUpload.presets) {
        const issue = validateStudioItems(preset, data[HERO_STUDIO_CHANGES][preset]);
        if (issue) {
          setError(studioField.Name, {
            type: 'validate',
            message: t('admin.heroStudio.validation.presetError', {
              preset: t(`admin.heroStudio.preset.${preset satisfies StudioPreset}`),
              issue: t(`admin.heroStudio.validation.${issue}`),
            }),
          });
          return;
        }
      }
      const baseUploads = Object.values(cleanedData).filter((value): value is File => value instanceof File);
      if ([...studioUpload.files, ...baseUploads].reduce((size, file) => size + file.size, 0) >= HERO_REQUEST_LIMIT) {
        setError(studioField.Name, { type: 'validate', message: t('admin.heroStudio.validation.requestSize') });
        return;
      }
    }
    const hasFileArray = formFields.some((field) => field.Type === "fileArray");
    let bodyToSend: any = cleanedData;
    if (hasFileArray) {
      const formData = new FormData();
      for (const key in cleanedData) {
        if (key !== "Images" && key !== "IsMainImages") {
          if (cleanedData[key] instanceof File) {
            formData.append(key, cleanedData[key]);
          } else {
            formData.append(key, cleanedData[key] ?? "");
          }
        } else {
          if (key == "Images") {
            const imagesFiles = cleanedData["Images"] || [];
            imagesFiles.forEach((file: File) => {
              formData.append("Images", file);
            });
          } else {
            const isMainImages = cleanedData["IsMainImages"] || [];
            isMainImages.forEach((isMain: boolean) => {
              formData.append("IsMainImages", isMain.toString());
            });
          }
        }
      }
      bodyToSend = formData;
    } else {
      const hasFile = studioUpload?.presets.length || formFields.some(
        (field) => field.Type === "file" || field.Type === "video",
      );
      if (hasFile) {
        const formData = new FormData();
        for (const key in cleanedData) {
          if (cleanedData[key] instanceof File) {
            formData.append(key, cleanedData[key]);
          } else if (cleanedData[key] !== undefined) {
            formData.append(key, cleanedData[key] ?? "");
          }
        }
        if (studioUpload?.presets.length) {
          formData.append('HeroMedia', JSON.stringify(studioUpload.presets));
          for (const file of studioUpload.files) formData.append('HeroMediaFiles', file);
        }
        bodyToSend = formData;
      }
    }
    saving.current = true;
    startTransition(async () => {
        try {
          const res = await saveEntity({
            endPoint: entityFormConfig.endPoint,
            body: bodyToSend,
            method: defaultValues?.id ? "PUT" : "POST",
          });
          if (res?.isSuccess) {
            Object.entries(formFields).forEach(([, v]) => {
              resetField(v.Name, undefined);
              setValue(v.Name, undefined);
            });
            route.push(`/${locale}/admin/${entityFormConfig.endPoint}`);
            route.refresh();
          } else {
            const { showErrorToast } = await import('@utils/core');
            showErrorToast(describeSaveError(res), '', 5000);
            if (studioField && !res?.fieldErrors?.length && res?.error) {
              setError(studioField.Name, { type: 'server', message: res.error });
            }
            // A multipart request can persist text before an upload fails. Retry against
            // that record so a second submission updates it instead of creating another.
            const savedId = Number(res?.data?.id);
            if (res?.errorCode === 'PARTIAL_SAVE' && Number.isSafeInteger(savedId) && savedId > 0) {
              route.push(`/${locale}/admin/${entityFormConfig.endPoint}/${savedId}`);
              route.refresh();
            }
          }
        } catch (err) {
          const { showErrorToast } = await import('@utils/core');
          showErrorToast(describeThrown(err), '', 5000);
        } finally {
          saving.current = false;
        }
    });
  };

  const handleResetButton = () => {
    if (studioField) {
      reset(defaultValues);
      return;
    }
    if (defaultValues) {
      Object.entries(formFields).forEach(([, v]) => {
        resetField(v.Name, defaultValues[v.Name]);
      });
    } else {
      Object.entries(formFields).forEach(([, v]) => {
        resetField(v.Name, undefined);
        setValue(v.Name, undefined);
      });
    }
  };

  useEffect(() => {
    if (defaultValues === undefined) {
      const emptyDefaults: Record<string, unknown> = {};
      formFields.forEach((field) => {
        const emptyValue =
          field.Type === "checkbox"
            ? false
            : field.Type === "number" || field.Type === "price"
              ? undefined
              : "";
        emptyDefaults[field.Name] = emptyValue;
        resetField(field.Name as any, { defaultValue: emptyValue });
        setValue(field.Name as any, emptyValue);
      });
      reset(emptyDefaults);
    } else {
      reset(defaultValues);
    }
  }, [defaultValues]);

  return (
    <div className={embedded ? 'flex flex-col gap-4' : 'admin-page'}>
      <FormHeader
        DisplayName={displayName}
        icon={
          <div
            className="flex justify-center items-center bg-[var(--admin-active)] rounded-xl w-11 h-11 text-primary [&>svg]:w-5 [&>svg]:h-5"
            dangerouslySetInnerHTML={{
              __html: entityFormConfig.entityIconBase64,
            }}
          />
        }
        isEdit={isEdit}
        resetField={handleResetButton}
        backHref={
          embedded
            ? undefined
            : `/${locale}/admin/${entityFormConfig.endPoint}?ByConfig=true`
        }
      />

      <form
        onSubmit={handleSubmit(handleAddOrUpdateRecord)}
        className="admin-panel flex flex-col overflow-hidden"
      >
        <div
          className={`hidden-show-scrollbar gap-4 sm:gap-5 grid grid-cols-1 md:grid-cols-2 p-4 sm:p-5 md:p-6 overflow-y-auto ${
            embedded
              ? 'max-h-[min(70dvh,calc(100dvh-300px))]'
              : 'max-h-[calc(100dvh-240px)] lg:max-h-[calc(100dvh-220px)]'
          }`}
        >
          {fieldGroups.map((group, groupIndex) => {
            const fields = group.fields.map((field) => (
              <div
                key={field.Name}
                className={
                  field.Type === "fileArray" || field.Type === "textarea" || field.Type === 'heroStudio'
                    ? "md:col-span-2 min-w-0"
                    : "min-w-0"
                }
              >
                <FormFieldRenderer
                  field={field}
                  defaultValues={defaultValues}
                  getValues={getValues}
                  watch={watch}
                  setValue={field.Type === 'heroStudio' ? (name, value, options) => {
                    clearErrors(field.Name);
                    setValue(name, value, options);
                  } : setValue}
                  trigger={trigger}
                  register={register(field.Name, getValidationRules(field))}
                  error={errors[field.Name]?.message as string | undefined}
                />
              </div>
            ));
            return group.label ? (
              <section key={`${group.label}-${groupIndex}`} className="md:col-span-2 min-w-0 pt-4 border-t border-[var(--admin-border)]">
                <h2 className="mb-4 font-display text-lg text-[var(--admin-text)]">{group.label}</h2>
                <div className="gap-4 sm:gap-5 grid grid-cols-1 md:grid-cols-2">{fields}</div>
              </section>
            ) : fields;
          })}
        </div>

        <div className="admin-form-actions">
          <Button
            type="button"
            variant="outline"
            className="admin-btn"
            onClick={handleResetButton}
            disabled={isPending}
          >
            {t("general.reset")}
          </Button>
          <Button
            className="admin-btn admin-btn-primary sm:min-w-32"
            type="submit"
            disabled={isPending}
          >
            {isPending ? t("general.saving") : t("general.save")}
          </Button>
        </div>
      </form>
    </div>
  );
}
