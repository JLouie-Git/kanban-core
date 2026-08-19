export type PageResult<TItem> = {
  items: TItem[]
  pageNumber: number
  pageSize: number
  totalCount: number
  totalPages: number
}

export type PagedApiResponse<TItem> = {
  items?: TItem[]
  page?: number
  pageNumber?: number
  pageSize?: number
  totalCount?: number
  totalPages?: number
}

function isPagedApiResponse<TItem>(response: unknown): response is PagedApiResponse<TItem> {
  return Boolean(
    response &&
    typeof response === 'object' &&
    'items' in response &&
    Array.isArray((response as PagedApiResponse<TItem>).items),
  )
}

export function toPageResult<TItem>(
  response: PagedApiResponse<TItem> | TItem[] | undefined,
): PageResult<TItem> {
  if (isPagedApiResponse<TItem>(response)) {
    const items = response.items ?? []

    return {
      items,
      pageNumber: response.page ?? response.pageNumber ?? 1,
      pageSize: response.pageSize ?? items.length,
      totalCount: response.totalCount ?? items.length,
      totalPages: response.totalPages ?? 1,
    }
  }

  const items = Array.isArray(response) ? response : []

  return {
    items,
    pageNumber: 1,
    pageSize: items.length,
    totalCount: items.length,
    totalPages: 1,
  }
}
